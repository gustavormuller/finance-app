# 030 — Bank sync

*Amended by 031: decisions 1, 2, 9, 14 and 15. The sync no longer waits for a review.*

## Goal

Bring the owner's PicPay and Nubank accounts and cards in through Pluggy, with no file and no column mapping. Every row still goes through 004's staging: reviewed before it is saved, deduplicated, undoable.

## Why now

The app is for the owner only, no longer a possible SaaS. Pluggy Passport is free for one person's own accounts (5 connections, read-only). Both banks are connected and the API was read on 2026-12-31.

## What the API really returns

Counts only; no real row belongs in this repository.

| Account | Rows, last 12 months | Notes |
|---|---|---|
| Nubank account | 53 | |
| Nubank card | 268 | purchases are **positive** |
| PicPay account | 397 | |
| PicPay card | 941 | purchases are **positive**; 84 instalment rows; 7 in USD; 93 pending; two pages |

- Every row has a unique `id`.
- `date` is a UTC instant. Read naively, up to 171 rows fall on a different day than in Brazil.
- 27 rows share day, amount and description with another row, so only the `id` can tell them apart.
- Both banks also return CDB positions. They are spec 032.

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Pipeline | Pluggy rows become `ParsedRow`s and enter `ImportStaging.StageAsync`. Dedupe, history, AI suggestion, preview, commit and undo are reused unchanged. |
| 2 | When | A button, "Atualizar bancos". Pluggy refreshes about once a day, so there is no nightly job yet. Synchronous, in the request, like 004. |
| 3 | Who | The Pluggy key reads the **owner's** bank, so no other user may reach it. Sign-in is restricted to `Auth:AllowedEmails`; Production refuses to boot when it is empty. The sync endpoints check the list again and answer 404 when it is empty or the user is not on it. Google login stays. An entry such as `@example.com` lists a whole domain, for the E2E run; outside Development it refuses the boot. **Amends ADR-010.** |
| 4 | Credentials | Configuration only (`Pluggy:ClientId`, `Pluggy:ClientSecret`, `Pluggy:Items:<name>`), in user secrets or the environment. Never in the database, a log or a response. They expire on 2027-06-29; an expired key gets its own message. |
| 5 | Port | None. Pluggy has one implementation and no second is foreseen (ADR-015), so a typed `PluggyClient` in `Infrastructure/` is called directly. Row mapping is a pure function in `Domain/Import/`. |
| 6 | Linking | The first sync shows each bank account and asks: create a new account, or link an existing one. The link is `Accounts.ExternalId`. |
| 7 | Sign | Bank accounts as sent. Card amounts inverted, so a purchase is negative and a bill payment positive. |
| 8 | Date | The day in `America/Sao_Paulo`. A value at exactly 00:00:00.000Z is a date without a time and keeps its day. Checked against the owner's PicPay CSV in checkpoint 2. |
| 8a | What is staged | Pluggy sends the whole year every time, so rows already in the account are counted and left out. Nothing new means no batch. A row the owner excluded, or a transaction they deleted, comes back as new. |
| 9 | Pending | Skipped and counted. A pending row can change or disappear; it arrives once posted. |
| 10 | Foreign purchases | `amountInAccountCurrency`. If it is missing, the row is Invalid with 004's currency message. |
| 11 | Instalments | One row per instalment on its own date, as the bank sends them. |
| 12 | Transfers | Pluggy's "Same person transfer", "Credit card payment", "Investments" and "Fixed income" suggest **Transferência**, so own money is not counted as spending. A remembered category wins over this. Other Pluggy categories are stored, not used. **Amends ADR-012** (a rung between history and AI). Confirmed by the owner: money into and out of a CDB is a transfer. |
| 13 | Pluggy's category | Kept on the staged row and on the transaction. The evals (029) can then measure it as one more method. |
| 14 | Open batches | One per **account** instead of one per user, so a sync can stage all four. An account with an open batch is skipped and says so. |
| 15 | Opening balance | On creating a bank account: bank balance minus the posted rows received, so the app starts equal to the bank. Cards start at 0, because a card balance follows the bill. Linking an existing account leaves its opening balance alone. |
| 16 | Failure | Each account is staged on its own. One bank failing does not lose the others. |
| 17 | Database | Real data goes into a new, empty database. `financas` keeps its demo data and is not migrated. The owner reviews the SQL first. |

## Found on the first real read

- 172 card rows are described only as "99", the ride app. The normaliser stripped digits and left them Invalid as "Descrição vazia". A description made only of digits is now kept.
- Both bank accounts end at the bank's balance after committing every row.

## Out of scope

- Fixed income (032), then Binance and B3
- Company accounts and the Personal/Company view; Wise and travel
- Removing the CSV mapping and export screens (a cleanup spec, once the sync has replaced them)
- A nightly sync, webhooks, payments of any kind
- The app's own MCP server

## Data model changes

Migration: `AddBankSync`. Review the SQL.

| Table | Change |
|---|---|
| `Accounts` | `ExternalId varchar(100) NULL`; unique `(UserId, ExternalId)` where not null |
| `StagedTransactions` | `ProviderCategory varchar(100) NULL` |
| `Transactions` | `ProviderCategory varchar(100) NULL` |
| `ImportBatches` | `IX_ImportBatches_UserId_Staged` becomes unique on `(UserId, AccountId)` where staged |

`ImportSource` gains `Pluggy = 3`; `CategorySource` gains `Provider = 5`. No backfill.

## API surface

| Method | Path | Answer |
|---|---|---|
| GET | `/api/bank-sync/accounts` | 200 `{ accounts, problems }`: `problems` names the banks that did not answer; each account comes with name, type, last four digits, balance, when the bank was last read, and the linked account id or null |
| PUT | `/api/bank-sync/accounts/{externalId}/link` | `{ accountId }` or `{ create: { name } }` → 200; 409 if that account is already linked |
| POST | `/api/bank-sync` | 200: per linked account `{ accountId, batchId?, ready, duplicates, invalid, pending, problem? }` |

404 when decision 3 does not allow the user or Pluggy is not configured. 502 with a pt-BR message when Pluggy cannot be reached or refuses the key. Mutations keep the origin check.

## UI behaviour

On **Contas**:

- "Atualizar bancos" with the time each bank was last read
- First use: the list of bank accounts, each with "Criar conta" or "Vincular a uma conta existente"
- After a sync, one line per account, e.g. "PicPay: 12 novos, 3 pendentes", with "Revisar", which leads to that account's import tab, where the review waits
- Transfers suggested by decision 12 are marked in the preview, as AI suggestions are
- Nothing is shown when the endpoints answer 404

## Checkpoints

1. Allowed emails, ADR-010 amendment.
2. `PluggyClient`, the row mapping, migration (SQL shown first).
3. Endpoints: accounts, link, sync; ADR-012 amendment.
4. Contas screen and the E2E.
5. New database and the first real sync, with the owner.

Each near 200 lines; split further if not.

## Test plan

### Unit

1. A card purchase becomes negative, a bill payment positive; a bank row keeps its sign
2. 01:30Z falls on the previous day; exactly 00:00:00.000Z keeps its day
3. A foreign purchase uses the converted amount; without one it is Invalid
4. Pending rows are left out and counted
5. The transfer categories suggest Transferência; any other suggests nothing

### Integration (Pluggy's HTTP faked with invented rows)

6. An email outside the list is refused and creates no user; Production with an empty list does not boot
7. A user outside the list gets 404 on every sync endpoint and no call reaches Pluggy
8. All pages are read
9. A second sync opens no batch and counts the rows as duplicates; two rows equal but for their `id` both import
10. A remembered category beats the transfer suggestion
11. An open batch on one account does not block another
12. A new bank account's balance equals the bank's after committing everything
13. One account failing leaves the others staged
14. An expired key gives its own message; the secret never appears in a response or a log
15. Undo removes exactly what a sync wrote
16. Another user cannot see or link the account (query filter)

### E2E

17. Against a stub Pluggy server: link, sync, review, commit, see the balance; sync again and nothing is new

## End-to-end verification

1. `bash scripts/verify.sh` and `bash scripts/verify-e2e.sh`
2. With the owner, on the new database: sync, commit, and compare each bank account's balance and one full month with the bank's own app

## Answered by the owner (2026-12-31)

- Money into and out of a CDB is Transferência.
- No history before January 2026 for now. If it is ever wanted, it comes from files.
- Binance is wanted, after fixed income.

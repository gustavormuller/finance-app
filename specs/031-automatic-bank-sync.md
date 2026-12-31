# 031 — Automatic bank sync

## Goal

The linked banks update by themselves, with no review to confirm, and a card shows what is owed.

## Why now

The owner's first use of 030, on 2026-12-31:

- Four accounts had to be confirmed by hand. They asked for the sync to be automatic.
- Both cards showed a **positive** balance and raised "Total em contas". A card started at zero, but the first payments received settled purchases made before the history begins.
- The PicPay card's latest purchases were missing. That bank sends everything on the open bill as pending, and 030 leaves pending rows out.

## What the API really returns

The PicPay card, read on 2026-12-31. No real figure belongs in this repository.

- Its balance is the whole limit in use, later instalments included.
- An instalment that falls on a later bill is pending, has more than one instalment and no `billPostDate`. The sum of those equals, to the cent, what the bank reports as its instalment limit in use, which confirms the rule.
- Owed now is the balance minus that sum.

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Review | None for a bank sync: rows are staged and committed at once. Files keep their review. Undo stays. **Amends 030 decision 1 and ARCHITECTURE §2**, at the owner's request. |
| 2 | When | A hosted job, at startup and then every `Pluggy:SyncEveryMinutes` (60; 0 turns it off). "Atualizar bancos" stays, for now. Linking an account brings its history in the same request. **Amends 030 decision 2 and ADR-003.** |
| 3 | For whom | The users on `Auth:AllowedEmails` who have a linked account, each in a scope acting for them, so the query filters stay on. |
| 4 | Pending on a card | Brought in, marked `Pending`. Each sync corrects its date, amount and description, clears the mark once posted, and removes it if the bank no longer sends it. A category the person chose is kept. **Amends 030 decision 9.** |
| 5 | Later instalments | Left out until the bank charges them. Their sum is shown, not counted in a balance. |
| 6 | Pending on a bank account | Still left out and counted: its balance does not include them. |
| 7 | Balance | After each sync the opening balance is set so that the account ends at the bank's balance; a card at minus what is owed now. This also repairs the cards 030 created. **Amends 030 decision 15**, for every linked account. |
| 8 | Deleted by hand, or undone | Comes back at the next sync. The bank is the authority on a linked account. |
| 9 | A file in review | That account is skipped and says so, as in 030. A bank batch left open by 030 is committed. |
| 10 | Nothing to save | A batch with no Ready row is discarded, so an unreadable row does not leave one behind every hour. |
| 11 | Two syncs at once | One at a time in the process (ADR-004: there is one process). |

## Out of scope

- The bank's categories mapped to the app's, for new and existing rows (next)
- Fixed income (032)
- A screen for later instalments, bill by bill

## Data model changes

Migration `AddPendingTransactions`: `Pending boolean NOT NULL DEFAULT false` on `Transactions` and `StagedTransactions`. SQL in `docs/migrations/031-AddPendingTransactions.sql`.

## API surface

`POST /api/bank-sync` answers, per linked account, `{ accountId, accountName, batchId?, added, removed, invalid, pending, laterInstalments, problem? }`. `batchId` is only there with a problem: the file in review. `PUT …/link` answers after the first sync of that account; a bank failing then does not undo the link.

## UI behaviour

- One line per account: "Banco Azul cartão: 12 novos · R$ 90,50 em parcelas futuras"
- "Revisar" only where a file is in review
- After an update every figure on screen is read again
- The section says that the banks update by themselves

## Test plan

### Unit

1. An instalment not yet charged is left out and summed; the charged one of the same purchase is brought in
2. A card's pending row is brought in, marked; a bank account's is left out and counted

### Integration

3. A sync saves by itself, and the account ends at the bank's balance; a second one brings nothing
4. A card ends at minus what is owed now, whatever came before its history
5. A card already wrong from 030 is repaired by the next sync
6. A pending row that posts is corrected and keeps the person's category; one that vanishes is removed
7. A file in review holds its own account only
8. A row that cannot be read leaves no batch behind
9. The job syncs a listed user with a linked account, with no request

### E2E

10. Link, and the history and both balances are there without a review; update again and nothing is new

## End-to-end verification

1. `bash scripts/verify.sh` and `bash scripts/verify-e2e.sh`
2. The owner's database after the merge: each card at minus what the bank says is owed now. Tried on a throwaway copy on 2026-12-31: exact on all four accounts

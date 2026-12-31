# 033 — Fixed income held at the banks

## Goal

The CDBs behind the "cofrinhos" and "caixinhas" of the linked banks appear in Investimentos and count in the net worth.

## Why now

Asked for by the owner on 2026-12-31. Since 030 money put into a cofrinho is a transfer: it leaves the account and shows up nowhere, so the net worth is too low.

## What the API really returns

Read on 2026-12-31 from both banks (`GET /investments?itemId=`).

- Each application is a CDB of its own, with what was put in, the balance net of taxes, the rate (a percentage of the CDI), the purchase and the due date
- The names the person gave the cofrinhos are not sent: both banks answer "CDB - issuer"
- One bank sends no movements at all, the other only the purchase. A position cannot be computed from movements
- Withdrawn ones stay in the list with a balance of zero

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Balance or movements | The bank's balance, one row per investment and day, never overwritten on a later day. **Amends ADR-006**: for these there are no movements to compute from, and the daily rows keep the history. |
| 2 | Which | Fixed income in BRL. Shares and funds stay in the portfolio kept by movements, so nothing counts twice. |
| 3 | Value | Net of taxes: what the bank would pay today. |
| 4 | When | With each bank sync (031). One bank failing is logged and keeps its last reading. |
| 5 | For whom | Only a user with an account linked at that bank, so another listed user never receives the owner's. |
| 6 | Withdrawn, or no longer sent | A zero on the day it is noticed; hidden from the list. |
| 7 | Net worth before the first reading | What was put in, from the purchase date, for what the bank's first reading held. What had been withdrawn before it is unknown and left out, so older months are a little low. |
| 8 | Returns | Not in TWR, XIRR or "Rentabilidade": without movements they would be guesses. The list shows the gain over what was put in. |

## Out of scope

- Naming a cofrinho or setting it a goal
- Projecting the balance to the due date
- Investments kept by hand at banks that are not linked

## Data model changes

Migration `AddBankInvestments`: table `BankInvestmentDaily`, keyed by user, the bank's id and the day. SQL in `docs/migrations/033-AddBankInvestments.sql`.

## API surface

`GET /api/investments/bank` → `{ total, investments: [{ id, bank, name, rate, rateType, dueDate, invested, value, gain, date }] }`, by bank, then value. `investments` of `GET /api/dashboard/net-worth` includes them.

## UI behaviour

- Investimentos: "Renda fixa nos bancos", grouped by bank, each with "CDB · 120% do CDI", the due date, value and gain. Absent when there is none
- Início: the net worth and "investido" include it

## Test plan

### Integration

1. A sync stores each active fixed-income investment; a withdrawn one and a share are left out
2. A second sync on the same day replaces the reading; one no longer sent goes to zero and leaves the list
3. A user with no account at that bank receives nothing, and sees nothing of anybody else's
4. A bank whose investments cannot be read still has its accounts synced
5. Net worth: the latest reading by each month's end; what was put in before the first reading; nothing before the purchase
6. Deleting the account deletes the rows

### Unit (web)

7. The list groups by bank and shows rate, due date, value and gain; nothing is drawn when empty

### E2E

8. After linking, the CDB is in Investimentos and "investido" on Início includes it

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: the total equals the sum of what the two banks answer

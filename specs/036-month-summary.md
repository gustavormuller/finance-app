# 036 — The month's income and expenses are right

## Goal

"Resumo do mês" counts a salary that arrives through another bank of the owner's as income, and a card bill once.

## Why now

Asked for by the owner on 2026-12-31: a month showed far less income than one salary, and about twice the real spending.

## What was wrong

- **The bill counted twice.** One bank sends the payment of its own card's bill as "Transfers", which says nothing, so it fell to "Outros", an expense. The purchases on the card are expenses already. On the card's side the same payment is "Credit card payment", a transfer.
- **The salary counted as nothing.** It is paid into a bank that is not linked and sent on by Pix. The connection calls that "Same person transfer", which is right for money going round between the owner's accounts and wrong for money the app sees for the first time.

`paymentData.payer.routingNumberISPB` says which bank a Pix came from. Every bill payment has, on the card, a row of the same amount within a day.

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Which row pays a bill | Money out of a linked bank account that matches a "Credit card payment" received by a linked card: same amount to the cent, at most 3 days apart, nearest first, each row once (`OwnMoney.Match`, 035). It becomes "Transferência". Descriptions are not read: each bank writes its own. |
| 2 | A card that is not linked | Its payment stays an expense: the app sees no purchases of it. |
| 3 | Which Pix is salary | Received, called "Same person transfer", from a bank listed in `Pluggy:SalaryBanks` (name to ISPB). It becomes "Salário". The owner says which bank only brings the salary; nothing in the data tells it from savings coming back. Empty by default, and then nothing changes. |
| 4 | Where the list lives | User secrets or the environment, as the rest of the section. The repository is public. |
| 5 | A person's choice | Kept. A bill payment filed by hand still uses up its match. |
| 6 | Rows already there | Corrected on the next sync: the bank sends the whole year every time. |
| 7 | Who chose | `CategorySource.Provider`: not a label (029). |

**Amends ADR-012**: two more rules of the bank connection, before the AI and after a person.

## Out of scope

- Linking the bank that receives the salary: the owner does not want it
- A screen for `SalaryBanks`
- Payments a bank calls "Credit card payment" that pay no card (a shop's payment company)

## Data model changes, API surface, UI behaviour

None.

## Test plan

### Unit

1. The match takes the days allowed as a parameter; 035's stays at one

### Integration

2. A bill payment becomes a transfer whichever of the two accounts is synced first; one with no card row, one four days away and one filed by hand do not
3. A Pix from a salary bank becomes "Salário", on a new row and on one already filed as a transfer; from another bank, money out, and one filed by hand do not
4. With no salary bank configured nothing changes

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: each month's bill payments are transfers, each salary is income, and no balance changes

# 040 — Money in is not always income

## Goal

Income is what the owner earned. A refund or a friend paying their share lowers the expenses, savings coming back are a transfer, and the owner's company has a category of its own.

## Why now

Asked for by the owner on 2026-12-31, after going through what the app called income: a third of the "Rendimentos" was their own savings, and every refund on a card was "Outras receitas".

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | A positive amount in an expense category | Allowed: money back. The category's total, the month's expenses and the net already sum signed amounts. An income category still refuses a negative one. |
| 2 | Who may file one | A person, on the form ("Gasto" or "Reembolso") and in the import's review, and the rules below. Never the sign default, the history or the AI: a positive row nobody explains is still "Outras receitas". |
| 3 | Money back on a card | Anything a card receives that is not a bill payment, unless the bank's category means income or a transfer here. Under the bank's expense category; else that of the purchase it gives back; else "Outros". |
| 4 | Which purchase it gives back | Money out of the same account, same amount, at most 90 days before; an expense before a transfer, then the nearest. |
| 5 | A Pix sent back | "Devolução …" received in a bank account: as decision 4, else "Outros". When the purchase was a transfer, so is the return. |
| 6 | A Pix from a person | Under R$ 500: "Reembolsos", an expense category. The owner splits purchases this way. From R$ 500 on it stays "Outras receitas" (a gift). |
| 7 | Who is a person | `paymentData.payer.documentNumber.type` is `CPF`, and the bank does not call it "Same person transfer". |
| 8 | The owner's company | A Pix whose payer's CNPJ is listed in `Pluggy:Companies` (name to CNPJ): "Empresa (PJ)", an income category. Configured outside the repository, as `SalaryBanks`. |
| 9 | Savings coming back (PicPay's "Cofrinho") | "Resgate na carteira Cofrinho" of R$ 200 or more is a transfer; below, it is the card's monthly cashback, and stays "Rendimentos". The bank sends nothing that tells them apart; the limit comes from a year of the owner's rows. |
| 10 | Wallet topped up from a card (PicPay's "Recarga em carteira…") | "Outros", as money back. The card's charge is in "Outros" and what the wallet then paid is an expense of its own, so what remains counted twice is only the card's fee. |
| 11 | "Reembolsos" and "Empresa (PJ)" | Created by the sync the first time a row needs one. No migration. |
| 12 | A person's choice, and rows already there | As 036: the choice is kept, the rest is corrected on the next sync. The source is `Provider`. |
| 13 | Shares of a month's categories | A category that ends on the other side of zero has a share of 0 and comes last. The others sum to 1. |
| 14 | What the AI analysis sees | A merchant is listed only when money was spent there. A Pix received names who sent it, and names of payers are never sent. |

**Amends 003, rule 3** (decision 1) and **ADR-012** (decisions 3 to 10).

## Out of scope

- One-off rows (a transfer from a bank that is not linked, an airdrop): the owner files them by hand
- Matching each reimbursement to the purchase it splits
- A screen for `Companies`, or for the limits

## Data model changes

None.

## API surface

`POST` and `PUT /api/transactions` and the staged row's `PATCH` accept a positive amount in an expense category.

## UI behaviour

- The form asks "Gasto" or "Reembolso" for an expense category, as it asks the direction of a transfer; a row being edited opens on its own
- The import's review offers expense categories on a positive row

## Test plan

### Unit

1. An expense category accepts either sign; an income one only a positive amount
2. The suggester never files a positive row as an expense; the AI's answer that does is dropped
3. Each rule of decisions 5 to 10, at its limits
4. The purchase a refund gives back (decision 4)
5. Shares with a category on the other side of zero
6. The form sends a refund as positive, and opens an existing one as "Reembolso"; the review offers both kinds

### Integration

7. A positive amount in an expense category is saved and lowers the month's expenses
8. A sync files each kind of money in, on new rows and on ones already filed; a person's choice stays; a second sync changes nothing
9. With no company configured, its Pix stays "Outras receitas" and no category is created
10. The analysis lists no payer

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: income and expenses of each month before and after, and no balance changes

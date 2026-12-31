# 032 — The bank's categories

## Goal

A row the bank already categorised is filed there by itself, the ones already in included, and the app remembers who chose each category.

## Why now

Asked for by the owner on 2026-12-31: after 031 nearly every row sits in "Outros" or "Outras receitas", although the bank sent a category with almost all of them (030 stores it unused).

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Mapping | A fixed table in `Domain/Import/BankCategories.cs`, from the names Pluggy publishes (`GET /categories`) to the app's default categories. One table for everybody, no screen. **Amends ADR-012.** |
| 2 | What stays unmapped | Whatever does not say what the money was for (Pix, transfers to others, "Other"), and what has no category here (education, donations, loans). It stays in the sign default. |
| 3 | New default categories | Compras, Viagem, Serviços, Taxas e impostos (expense) and Rendimentos (income). The bank sends all five often and nothing existing fits. The migration adds them to existing users once; deleting or renaming one afterwards is respected, and its rows go to the sign default. |
| 4 | Order | What the person chose for that description → the bank → any other history → sign default. A category that only came from the default, or from the bank on another row, does not outrank what the bank says about this row. |
| 5 | Refunds | The kind must still agree with the sign: money back from a shop is not filed under Compras. |
| 6 | Who chose | `Transactions.CategorySource`, with the values staged rows already have. Changing the category in the app, or typing the row by hand, makes it `User`. Editing anything else does not. |
| 7 | Rows already in | Each sync refiles rows of the account that are in a sign default, carry a bank category and have source `None` (written before this spec). Once refiled they have a source, so a later choice of "Outros" by the person is never undone. |
| 8 | Own money | Buying funds, shares and automatic investments join 030's transfers, like fixed income already did. |
| 9 | Evals (029) | Only source `User` is a label. The bank's category must not be one, or the bank would be measured against itself. |

## Out of scope

- Showing in the list who chose the category
- Investments held at the banks (033)
- Editing the mapping

## Data model changes

Migration `AddCategorySource`: `CategorySource integer NOT NULL DEFAULT 0` on `Transactions`, and the five categories for every existing user that lacks them. SQL in `docs/migrations/032-AddCategorySource.sql`.

## API surface

None.

## UI behaviour

None new: the categories show up where categories already do.

## Test plan

### Unit

1. A bank category gives the expected app category; an unknown one, or a Pix, gives none
2. Every category the table names is a default category
3. The bank beats the default, loses to history, and is refused when the sign disagrees

### Integration

4. New rows are filed by the bank's category; a refund and a Pix go to the sign default
5. The person's choice for a description beats the bank, even when the choice was "Outros"
6. Rows from before this spec are refiled at the next sync; rows the person filed are not
7. Changing the category marks the row `User`; editing only the description does not
8. The migration adds the missing categories once, and leaves one of the same name alone

### E2E

9. After linking, the bakery is under Alimentação and the pharmacy under Saúde

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: how many rows leave the sign defaults, and no balance changes. Tried on 2026-12-31: about 8% of the expenses stay in "Outros", nearly all Pix and transfers to people, and all four balances are the same

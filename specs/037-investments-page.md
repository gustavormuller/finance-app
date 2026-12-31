# 037 — Investments as the owner thinks of them

## Goal

A cofrinho is one line, "Patrimônio investido" is everything invested, Binance asks for attention only when it needs it, and a card's bill has its own name on Início.

## Why now

Asked for by the owner on 2026-12-31, after using 033 and 034.

## Why a cofrinho came as several CDBs

Each deposit into a cofrinho or caixinha issues a CDB of its own, with its own date and due date, and that is what the bank reports: three deposits made on three days are three CDBs, of exactly those amounts. The name of the cofrinho is not sent (033).

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | What is one cofrinho | The same bank, name, rate and kind of rate. Two cofrinhos with the same rate at one bank cannot be told apart and show as one line. |
| 2 | Where it is grouped | In `GET /api/investments/bank`. The stored rows stay one per CDB (ADR-006, amendment 033). |
| 3 | Due date of a line | The first one, and how many deposits there are. |
| 4 | "Patrimônio investido" | The portfolio plus the banks' fixed income, which is one more class of the allocation, "Renda fixa". Its cost is what was put in; one with no such figure adds its value and no result. |
| 5 | With fixed income only | The card is shown without any position. |
| 6 | Binance | Once imported, the card leaves Investimentos: the job does it. It comes back with a message, and no button, when the last run failed or when Binance holds a different amount than the movements add up to. |
| 7 | Where the last run is kept | In memory. The next run, at the start of the app, writes it again. |
| 8 | The card in the net worth | Still subtracted. Net worth is what is owned minus what is owed, and personal finance apps count the card as a debt. What was confusing is "Em contas" going negative, so Início says "Em contas" and "Cartões a pagar" apart; the total does not change. |

## Out of scope

- Naming a cofrinho
- The movements behind each deposit

## Data model changes

None.

## API surface

- `GET /api/investments/bank`: each entry is a group, with `deposits` (how many CDBs) and `dueDate` (the first). `id` is stable for the group
- The portfolio summary's totals and allocation include the fixed income, under the class `FixedIncome`
- `GET /api/investments/binance` → `{ imported, problems: [string] }`

## UI behaviour

- "CDB · 120% do CDI", then "4 depósitos · o primeiro vence em 14/09/2028"
- "Patrimônio investido" with "Renda fixa"
- Binance: the import card before the first import, its result until the page is left, then nothing unless there is a problem
- Início: "Em contas R$ … · Cartões a pagar R$ … · investido R$ …"; the middle one is absent when no card owes

## Test plan

### Integration

1. CDBs of one bank and rate are one entry, summed; another rate or bank is another
2. The summary includes the fixed income in the total, the result and the allocation, and works with no position
3. Binance: a run with a difference, and one that failed, are reported to the one user; a clean run clears them

### Unit (web)

4. The line of a group, and of a single deposit
5. "Renda fixa" in the allocation; the card with fixed income only
6. Binance: the button before the first import, nothing after, the message when there is a problem
7. Início: accounts and cards apart, and only accounts when no card owes

### E2E

8. The existing flows of 033 and 034, adjusted

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: one line per cofrinho, and "Patrimônio investido" equal to "investido" on Início

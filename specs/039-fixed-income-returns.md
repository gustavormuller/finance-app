# 039 — Fixed income in the portfolio's return

## Goal

"Rentabilidade da carteira" measures everything invested, the banks' fixed income included.

## Why now

Asked for by the owner on 2026-12-31. 033 (decision 8) left it out because the banks send no movements; the return then measured the only coin in the portfolio and called it the portfolio.

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | What is known | For each CDB held at its first reading: the day it was bought, what was put in, the rate, and the value on every day read since. |
| 2 | Value between the purchase and the first reading | Estimated: `invested + (first value - invested) x (g(d) - 1) / (g(first) - 1)`, where `g` accumulates the CDI at the CDB's percentage since the purchase. It is what was put in on the first day and what the bank said on the last, so only the path between is estimated and the total gain is the bank's. With no CDI, or a rate that is not a percentage of it, the path is a straight line. |
| 3 | From the first reading on | The reading, carried forward over days without one. |
| 4 | Flows | A purchase is a contribution of what was put in, on its day. When what was put in falls between two readings, the withdrawal is that same proportion of the previous value. When it is gone, the whole previous value. |
| 5 | No purchase date or no amount put in | It enters as a contribution of its value on its first reading. |
| 6 | Withdrawn before the first reading | Unknown to the bank's answer, and left out, as in the net worth (033, decision 7). |
| 7 | Where it enters | The portfolio's TWR, XIRR, timing effect and chart. Not an asset's own page. |
| 8 | The last day | The portfolio's last valued day, as before; with no position, the last reading. |
| 9 | Net of taxes | As the bank reports it (033, decision 3), so against a gross CDI it looks a little worse than its rate. |
| 10 | Stored or computed | Computed on each read, from `BankInvestmentDaily`. Nothing new is stored. |

**Amends ADR-006** (amendment 033), which kept it out of TWR and XIRR.

## Out of scope

- The history of what was withdrawn before the first reading
- Fixed income kept by hand

## Data model changes, API surface

None. `GET /api/returns/portfolio` measures more.

## UI behaviour

- Investimentos shows the card with fixed income and no position
- Under it and under Rentabilidade's headline, only when there is fixed income: "Inclui a renda fixa que você tem hoje nos bancos. O que foi resgatado antes de DD/MM/AAAA não aparece, porque o banco não informa." The date is the first reading's, sent as `fixedIncomeSince` (null without any)

## Test plan

### Unit (exact decimals, worked by hand)

1. The path meets what was put in and the first reading; it follows the CDI between, and is a line without it
2. Readings after it, a gap carried forward
3. Flows: the purchase, a partial withdrawal, the end, a purchase after the first reading, one with no date
4. The first reading on the day of the purchase

### Integration

5. The portfolio with a coin and a CDB: TWR and XIRR against figures worked by hand
6. A CDB and no position
7. A period that starts after the purchase opens with the estimated value
8. An asset's own return does not change; another user's rows do not enter

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: the return opens on the first purchase of either kind and its last value equals "Patrimônio investido"

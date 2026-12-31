# 035 — Money sent to Binance is not spending

## Goal

A Pix that deposits at Binance is a transfer, not a purchase.

## Why now

Found on 2026-12-31 while building 034. The Pix goes to a payment company, so the bank calls it "Gaming" or "Services", and since 032 that files it under Lazer or Serviços. The money then counts as spent and as invested.

## What the API really returns

`GET /sapi/v1/fiat/orders` has every deposit and withdrawal in BRL with its amount, time and status. All the successful deposits of the period the bank covers match a row at the bank, by amount and by day (at most one apart).

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | How | By amount and day, against Binance's own list. The names of the payment companies change and serve other shops too. |
| 2 | Which rows | Linked accounts only. The same amount to the cent, one day apart at most, the nearest day first, each row for one deposit. A row the bank calls an investment (a cofrinho) is never the match. |
| 3 | Small amounts | Under R$ 100 is left alone: a coincidence with an ordinary purchase is likelier. |
| 4 | A person's choice | Kept, and its row still counts as the match, so the deposit does not look for another. |
| 5 | Who chose | `CategorySource.Provider`: not a label (029). |
| 6 | Withdrawals | The same, for money coming back. |
| 7 | When | With each Binance import (034), which the job now runs after the banks. A deposit list that cannot be read leaves the trades imported. **Amends ADR-012.** |

A deposit made from a bank that is not linked has no row here, and could take a purchase of the same amount on the same day. Changing the category by hand undoes it for good.

## Out of scope

- Other exchanges and brokers

## Data model changes, API surface, UI behaviour

None.

## Test plan

### Unit

1. Nearest day, one row per deposit, sign, and nothing beyond a day

### Integration

2. A deposit's row becomes a transfer; a person's choice, a cofrinho, a small amount and a failed deposit do not
3. The deposits cannot be read: the purchases are still imported

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: every deposit of the period has its transfer, and no balance changes

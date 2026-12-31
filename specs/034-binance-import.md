# 034 — Binance purchases into the portfolio

## Goal

What the owner bought and sold on Binance is in Investimentos by itself, with its cost and its return.

## Why now

Asked for by the owner on 2026-12-31. Pluggy's free key does not reach Binance; Binance has a read-only API of its own, at no cost.

## What the API really returns

Read on 2026-12-31 with the owner's key. No real figure belongs in this repository.

- `GET /api/v3/account` has the balances; most are leftovers worth cents
- `GET /api/v3/myTrades` takes one pair at a time and goes back to the first trade with `fromId=0`. One order comes in several fills
- The fee of a purchase comes out of the coin bought
- For the coin held, bought minus fees equals the balance to the last digit, so its movements are complete
- A key with no IP restriction can only read (Binance's FAQ on API keys)

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Balance or movements | Movements, as ADR-006 asks: they give cost, TWR and XIRR. The balance is only compared with them. |
| 2 | Which coins | Worth R$ 10 or more, or already imported, with a pair in BRL. Trades in BRL and in USDT are read. |
| 3 | One movement | The fills of one order on one day in Brazil. The quantity is net of a fee paid in the coin; a fee in the quote currency goes to `Fees`. One paid in a third coin is not counted. |
| 4 | Trades in USDT | Converted at the USDTBRL close of the day, since the position is in BRL. |
| 5 | Twice | `Movement.ExternalId`, unique per user. A movement whose quantity differs from Binance's (an order still filling) takes Binance's. One deleted by hand comes back. |
| 6 | Balance and movements differ | Coins also arrive by deposit or reward, and leave by withdrawal or Earn. The movements stay and the screen says both quantities, rather than inventing a purchase. |
| 7 | For whom | The key reads one person's account, so: only the listed addresses (030, decision 3), and the first import is asked for on the screen. After that it runs with the bank sync (031). |
| 8 | The key | `Binance:ApiKey` and `Binance:SecretKey`, in user secrets or the environment. A key that can trade, transfer or withdraw is refused. |
| 9 | Prices | The coin enters the catalogue on Binance's BRL pair (019), and a market-data sync starts at once. |

## Out of scope

- Deposits in BRL seen as spending at the bank: 035
- Convert, Earn, rewards, futures, margin
- Taxes

## Data model changes

Migration `AddMovementExternalId`: `Movements.ExternalId varchar(100) NULL` and a unique index on `(UserId, ExternalId)` where it is not null. SQL in `docs/migrations/034-AddMovementExternalId.sql`.

## API surface

Both are a 404 without a key, or to an address not on the list.

- `GET /api/investments/binance` → `{ imported }`
- `POST /api/investments/binance` → `[{ ticker, added, quantity, held, problem }]`; 502 with the reason when Binance does not answer or the key is refused

## UI behaviour

Investimentos: a "Binance" card with "Importar da Binance", then "Atualizar Binance", and what the last update brought. Absent on a 404.

## Test plan

### Unit

1. Fills of one order become one movement; fees in the coin, in the quote currency and in a third one; days in Brazil

### Integration

2. The purchases become the position, and a second import adds nothing
3. A trade in USDT is converted; a leftover is ignored; a sale is a sale
4. An order still filling is corrected
5. A balance that differs is reported and invents nothing
6. A key that can trade or withdraw is refused, as is a wrong one; neither appears in the answer
7. A 404 without a key and for an address not listed
8. The scheduled sync reads Binance only for whoever imported once

### Unit (web)

9. Nothing on a 404; the result and a difference are said

### E2E

10. The owner imports and the coin is under "Posições"

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. On a throwaway copy of the owner's database: the quantity equals Binance's balance

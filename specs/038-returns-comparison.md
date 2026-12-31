# 038 — A returns chart that can be read

## Goal

Lines told apart by colour, inflation as it is, one interest rate instead of two, and the usual periods one click away.

## Why now

Asked for by the owner on 2026-12-31.

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Telling lines apart | By colour. The portfolio keeps the primary colour, thicker and solid; each benchmark has a colour of its own and one shared thin dash. The same benchmark always has the same colour. Replaces 008's grey lines with five dashes. |
| 2 | Colour is never alone | The name stands beside the swatch in the tooltip and on the toggles, and the hidden table stays. |
| 3 | The tooltip | A swatch in the line's colour before each name, the portfolio first and in bold. |
| 4 | Inflation | `IPCA`, with no spread, replaces `IPCA6`. |
| 5 | CDI and SELIC | Only the CDI is offered, in the returns and in Comparar: the two differ by about a tenth of a point a year. The stored SELIC series stays. |
| 6 | Periods | 30 days, 3 months, 6 months, 1 year, 3 years, 5 years, beside this year, since the beginning and custom. The base day is exactly that long before today. |
| 7 | A period longer than the portfolio | Starts at the first movement, as 008 already does. |

A saved address of Comparar that names SELIC opens without it.

## Out of scope

- The periods of Comparar (026)
- The accumulator's spread, which stays available to the configuration

## Data model changes

None.

## API surface

`period` of `GET /api/returns/*` also takes `30d`, `3m`, `6m`, `3y` and `5y`; `12m` stays. `benchmarks` has `IPCA` instead of `IPCA6` and no `SELIC`.

## UI behaviour

The buttons, on Rentabilidade, on an asset's returns and on the card of Investimentos: "30 dias", "3 meses", "6 meses", "No ano", "1 ano", "3 anos", "5 anos", "Desde o início"; "Personalizado" where it already is.

## Test plan

### Unit

1. Each period's first day, over a month's end and a leap day
2. The configured benchmarks boot, and are CDI, IPCA, USDBRL and IVVB11

### Integration

3. Each new `period` is accepted; an unknown one is a 400 in Portuguese naming them

### Unit (web)

4. The presets on both screens, and the request each makes
5. The tooltip names each line beside its colour, the portfolio first
6. Neither SELIC nor "IPCA + 6%" is offered; an address with SELIC opens without it

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite
2. A look at both themes, on a phone's width too

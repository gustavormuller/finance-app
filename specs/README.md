# Specs

One file per feature: `specs/NNN-name.md`. The spec is written in Session A, reviewed
by a human, and is the contract Session B implements against. If there is no spec for
a task, there is no task.

Each spec contains:

- Goal, in two sentences
- Out of scope, explicitly
- Data model changes (tables, columns, indexes, migrations)
- API surface (method, path, request, response, status codes)
- UI behaviour, if any
- Test plan: unit tests, integration tests, and the E2E path if applicable
- An end-to-end verification step that proves the feature works
- Open questions, if any remain

## Feature sequence

| # | Feature | Covers |
|---|---|---|
| 000 | bootstrap | repo, tooling, verification harness |
| 001 | walking-skeleton | `/api/health` + Vite proxy + one DB round trip |
| 002 | identity | Identity, Google OAuth, cookie session, `UserId` filters |
| 003 | transactions | `Money` value object, CRUD, dashboard list |
| 004 | import | OFX/CSV parse, staging, dedupe, preview, undo |
| 005 | dashboard | balances, category breakdown, monthly series |
| 006 | market-data | provider ports, daily sync job, backfill |
| 007 | investments | assets, movements, `portfolio_daily` snapshots |
| 008 | returns | TWR, XIRR, benchmark comparison |
| 009 | ai-analysis | categorization cascade, monthly analysis, budget cap |
| 010 | deploy | Oracle instance, Caddy, Tunnel, backups |
| 011 | import-excel | `.xls`/`.xlsx` through the CSV mapping |
| 012 | design-obsidiana | the Obsidiana look, dark and light themes |
| 013 | categories-table | categories as a table with usage, edited in place |
| 014 | net-worth | net worth over time, compact in the dashboard hero |
| 015 | accounts-import | accounts as the home of import and its history |
| 016 | investments-returns | returns first on the investments page, R$ and US$ |
| 017 | cleanup | comments that earn their place, no dead code |
| 018 | performance | measured: slow queries, snapshot rebuild, bundle splitting, refetches |
| 019 | market-data-keyless | Binance crypto in BRL, a missing key explains itself, the keys guide |
| 020 | architecture | a review against the ADRs, one home for duplicated logic |
| 021 | export-transactions | the filtered transactions as a CSV Excel pt-BR opens as a table |
| 022 | pwa | manifest, icons, a service worker that never touches `/api` |
| 023 | delete-account | "Excluir minha conta": everything the user owns, in one transaction |
| 024 | e2e-coverage | every flow on the site driven by an E2E test, or listed as not reachable |
| 025 | yahoo-full-history | Yahoo Finance first and keyless, raw and adjusted closes, full history back to 1994 |
| 026 | compare | any catalogue asset or benchmark side by side, base 100, in its own currency or at PTAX |
| 027 | e2e-bugs | the seven bugs 024's E2E suite found, fixed; its `test.fixme`s pass |
| 028 | refusals-and-late-saves | no English refusal on screen; a late save closes only its own form |
| 029 | categorisation-evals | each way of categorising measured on the owner's labels: accuracy, cost, latency |
| 030 | bank-sync | PicPay and Nubank through Pluggy into the import preview; sign-in for the owner only |
| 031 | automatic-bank-sync | the bank sync runs and saves by itself; a card's balance is what is owed |
| 032 | bank-categories | the bank's own category files the row, and who chose it is kept |
| 033 | bank-investments | the fixed income behind the cofrinhos, in Investimentos and the net worth |
| 034 | binance-import | purchases on Binance become movements, by a read-only key |
| 035 | binance-deposits | a Pix that deposits at Binance is a transfer, not spending |
| 040 | money-in | a refund or a friend's share lowers the expenses, and the company's money has its own category |
| 041 | generic-descriptions | correcting one "PIX recebido" does not decide the category of the next ones |
| 042 | session-survives-restart | an API that is restarting is waited for, not taken for a sign-out |

One number per session set. If a feature needs more than three sessions, it was scoped
too large — split it.

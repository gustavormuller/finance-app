# 041 — A description that names nobody teaches nothing

## Goal

Correcting one "PIX recebido" must not decide the category of every Pix that comes after it.

## Why now

Found on 2026-12-31 while correcting two rows for the owner. PicPay describes every Pix it receives as "PIX recebido", whoever sent it. The history (ADR-012, rung 2) prefers what a person chose for the same description, so filing one of them as a transfer would file the next gift or payment as a transfer too, and it would leave the month's income unnoticed.

## Decisions made in this spec

| # | Question | Decision |
|---|---|---|
| 1 | Which descriptions | A fixed list of normalized descriptions that say only the operation: a Pix, TED or transfer received, sent or returned, with no name. The whole description has to match: "PIX ENVIADO <name>" still teaches. |
| 2 | What changes for them | The history is not asked. The bank's category, the rules of 036 and 040 and the sign default decide, as for a description never seen. |
| 3 | The corrected row | Keeps the person's category, as before. |
| 4 | Duplicates and the AI | Unchanged: both still use the description. |
| 5 | Rows already filed | None is changed. |

**Amends ADR-012** (decision 2).

## Out of scope

- Learning from who sent the Pix, which would need the payer stored on the row

## Data model changes

None.

## API surface

None.

## UI behaviour

None.

## Test plan

### Unit

1. The bare descriptions are recognised whatever their case, accents and digits; one with a name is not

### Integration

2. After a person files one "PIX recebido", the next one takes the default; a description with a name still follows the choice

## End-to-end verification

1. `bash scripts/verify.sh` and the E2E suite

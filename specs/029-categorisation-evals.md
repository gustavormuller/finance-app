# 029 — Categorisation evals

## Goal

Measure how often each way of categorising a transaction agrees with the owner, on the owner's own
labelled transactions, with its cost and latency. The result is one table that says whether
retrieval (RAG) and which model deserve a place in ADR-012's cascade; the app's behaviour does not
change here.

## Decisions made in this spec

Marked **(review)** where the spec picked a default a person should confirm.

| # | Question | Decision |
|---|---|---|
| 1 | Where it lives, in what language | `evals/`, Python 3.12, outside the .NET solution and never deployed. Offline analysis, not app code, and Python is where the retrieval libraries are. **(review)** |
| 2 | Where the labels come from | The app's database, read directly and read-only by the loader, because the CSV export is going away. A label is a category the owner chose: `Transactions.CategorySource` is `User` (032). The category the bank or a default gave is never one. Data comes from the bank sync (030), which must land first. |
| 3 | Rows that are not labels | Every row whose source is not `User` is dropped, and the report says how many. **Open since 032:** the owner corrects only what is wrong, so corrections alone hold mostly the bank's mistakes and would make it look worse than it is. The test set needs a random sample of descriptions the owner reviewed one by one, the right ones confirmed too; how to confirm one in the app is to be decided before checkpoint 1. **(review)** |
| 4 | History and test | Split by date, never at random: the newest rows are the test, everything before them is history, as in a real import. The rows just before the test are the validation slice, the only one settings (k, thresholds, prompt wording) may be tuned on. |
| 5 | One vote per merchant | The test set keeps one row per normalized description and kind, so a merchant seen 20 times does not count 20 times. |
| 6 | The number that matters | Accuracy on **unseen** descriptions: test rows with no exact match in history. Those are the only rows rung 3 receives in the app; the rest are already answered by rung 2. Accuracy over all rows is reported beside it. |
| 7 | How much data | At least 100 unseen descriptions in the test before drawing a conclusion. Fewer still produces a table, marked as too small to decide on. |
| 8 | The prompt | Moves from the constant in `AiCategorisation.cs` to `Infrastructure/Ai/Prompts/categorisation.md` with a version header, like the monthly analysis's. The app and the evals read the same file, so the eval cannot drift from what the app sends. Text unchanged. |
| 9 | Description normalisation | Ported to Python. One JSON file of cases is run by both the C# and the Python tests, so the two cannot disagree silently. |
| 10 | Privacy | The repository is public. The dataset and per-row results go to `evals/private/`, ignored by git. Only aggregate numbers are committed, plus a small invented dataset the tests use. Paid runs send what the app already sends: normalized descriptions and category names, never amounts or dates. Descriptions of transfers can contain people's names. **(review)** |
| 11 | Embeddings | A multilingual model run locally, so retrieval sends nothing to a third party. The model is chosen in checkpoint 3 and recorded here. |
| 12 | Spending | A paid run prints its estimated cost and needs `--yes`. It stops before passing `--max-usd`, 2.00 by default. Answers are cached on disk by model, prompt and input: re-scoring is free. **(review)** |
| 13 | Verification | `bash scripts/verify-evals.sh`, separate from `verify.sh`, so building the app does not start to need Python. It never calls a paid API. |

## What is compared

| Method | What it answers |
|---|---|
| A. Sign default | The floor |
| A2. The bank's category | The table in `BankCategories` (032): free, and what the app does today |
| B. Exact history | Rung 2 today. Answers nothing on unseen rows, by definition |
| C. Similar text | Nearest past descriptions by character n-grams. Free, no model |
| D. Similar meaning | Nearest past descriptions by local embeddings |
| E. Model alone | Rung 3 today, same prompt and batches of 40 |
| F. Model + examples | E, plus the owner's most similar past transactions and their categories: the RAG candidate |

E and F run on `claude-haiku-4-5` (the app's current model), `claude-haiku-5-5` and
`claude-sonnet-5-6`. F uses whichever of C or D retrieves better on the validation slice.

## What is reported

For each method, on unseen rows and on all rows:

- **Accuracy**: exact category, and main category only ("Alimentação" when the label is
  "Alimentação > Padaria")
- **Coverage**: how many rows it answered, and accuracy among those
- **Interval**: 95% bootstrap interval, since the test set is small
- **Cost** per 1,000 rows and **latency** per batch; tokens as the API reports them
- Retrieval only: how often the right category is among the k examples found

Plus the most confused category pairs. Per-row errors stay in `evals/private/`.

## What the result decides

- F beats E on unseen rows by at least 5 points, and the paired interval of the difference excludes
  zero: a later spec adds retrieval to the cascade (pgvector, and an amendment to ADR-012).
- C or D does as well as F: that spec adds it instead, and most rows never need the model.
- Neither: retrieval is not added. That is a result too, and it is published the same way.
- A cheaper model does as well as the current one: a configuration change, no spec.

**(review)**

## Out of scope

- Any change to what the app suggests; pgvector, embeddings or new tables in the app
- Evals of the monthly analysis (a later spec)
- The MCP server and questions in free text
- Fine-tuning or training a classifier
- A UI for labelling: the app's category editing is the labelling tool

## Data model changes

None. No migration.

## API surface

None.

## UI behaviour

None.

## Layout

```
evals/
  pyproject.toml          pinned dependencies
  README.md               how to run it, and the results table
  finance_evals/          loader, split, methods, scoring, report
  tests/                  pytest, on the invented dataset
  fixtures/               invented dataset, normalisation cases
  private/                ignored by git: the dataset, the cache, per-row results
```

## Checkpoints

1. The prompt file, the loader, the split, scoring, and methods A to C. Free to run.
2. Method E, with the cache, the cost estimate and the spending stop.
3. Methods D and F, the report, and the results table in `evals/README.md`.

## Test plan

### Unit — `api.tests`

1. The prompt file loads, has a version, and is the text sent to the provider
2. Every normalisation case in the shared file gives the expected key

### Unit — `evals/tests`

3. The same normalisation cases, in Python
4. The loader reads one user's committed rows with main and subcategory, and cannot write
5. Default-category rows are dropped and counted
6. No history row is dated on or after the first test row; validation sits between them
7. A repeated description appears once in the test
8. "Seen" and "unseen" match rung 2's rule
9. Accuracy, coverage and the interval on a hand-computed example
10. An unanswered row lowers coverage and counts as wrong in accuracy
11. A category the owner does not have, or of the wrong kind, counts as unanswered, as in the app
12. The examples given to F come only from history
13. A run without `--yes` makes no call; a run stops before passing `--max-usd`
14. A cached answer is not paid for twice
15. The committed report contains no description from the dataset

Amounts and costs are `Decimal`, never `float`.

### E2E

None new. The existing import and AI flows must stay green after the prompt moves.

## End-to-end verification

```
bash scripts/verify.sh
bash scripts/verify-e2e.sh
bash scripts/verify-evals.sh
```

Then, with the owner:

1. Sync the real accounts (030) into the new database, not the demo one
2. Correct the categories in the app, then load the dataset into `evals/private/`
3. Run A to C, and check that the unseen count reaches 100
4. Read the cost estimate and approve it before the paid run
5. Read 20 of the best method's errors: is the method wrong, or the label?
6. `git status` shows nothing from `evals/private/`

## Definition of done

- The three scripts are green
- `evals/README.md` has the table with real numbers, the size of the test set and the date
- The decision above is taken and written down
- Nothing from the owner's statements is in git

## Open questions

- The sync brings 12 months (about 1,650 rows). Does that leave 100 unseen descriptions in the test? Counted in checkpoint 1.
- Is sending real descriptions to Anthropic, including names in Pix transfers, acceptable, or should
  Pix rows be left out of paid runs?

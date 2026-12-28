# POC-14C · Large reports

Does `ch-arch check` keep its decision, counts and locations when a project has thousands of findings?

## Result

Yes. The CLI used to drop the whole report at 1 MiB and return `check-failed` with exit 2. On a fixture with short paths that happened at about 5,300 findings. A blocked project then looked like a broken check.

| Report from the compiler adapter | What the CLI returns |
| --- | --- |
| Up to 16 MiB, about 80,000 findings with short paths | Every finding, as before |
| Larger | A summary with one entry per file and rule. Each entry has the first location and a count. The decision and exit code are the ones the full list would give |
| Even the summary is larger than 16 MiB | `check-failed` with the number of findings per rule and the number of files |
| Cut off, incomplete or inconsistent | `check-failed` |

[13 cases](results/evidence.json) cover these rows. The same fixture with 6,000 findings returns `output-limit` from the previous CLI and a full `block` report from this one.

## Reading a summary

A report without a `summary` field lists every finding. Nothing changes for those reports.

- **JSON.** `summary` holds the real number of `findings` and the number of `entries`. Each diagnostic has a `count`.
- **SARIF.** `runs[0].properties.summary` holds the same numbers. Each result uses the standard `occurrenceCount`.
- **Text.** An entry that stands for several findings ends with `(first of 200 in this file)`. The line before the decision gives both totals.

Tools that count `diagnostics` must add up `count` when `summary` is present. Under the Pragmatic profile, state changes in a named entity are grouped apart from other findings, so one forbidden call among 10,000 reviews still blocks.

## How it works

- The adapter measures its reply and summarizes only when the full one does not fit. No option turns this on.
- The adapter sends the total number of findings. The CLI adds up the entries, compares the sum with the total and derives the decision again.
- The limit belongs to this built-in adapter. Other [CORE04](../../core/poc-core04/README.md) plugins keep 1 MiB.

The harness puts a small program in front of `dotnet` that cuts or edits the adapter's answer. It tests an answer cut in half, half of the entries missing, a wrong count, a missing count, an empty list that claims to pass and extra output past the limit. All six fail the check.

## Reproduce

Use Linux with .NET SDK 11.0.101, a .NET 10.0.1xx SDK and Python 3.12. The run takes about four minutes.

```bash
python3 research/fcis/poc-14c/verify.py
```

Add `--record` only when deliberately updating the evidence.

## Limits

- The counts are fixture sizes with short messages. Long paths reach the limit sooner. JSON uses six bytes for each Thai character, so Thai folder names do too.
- A summary leaves out every location after the first in each file. Fix or split the project to see the rest.
- The 270-second limit for one check still applies. A local run with 69,000 findings took 145 seconds, most of it in the compiler.
- Other tools have their own limits on SARIF size and number of results. This experiment does not test them.

# Team dashboard

[CLI](cli-reference.md) · [CI/CD](ci-cd.md) · [JSON contract](#contract) · [ภาษาไทย](dashboard.th.md)

`ch-arch dashboard` combines results from several repositories into one HTML file that works offline. Select a status to filter the list, or search for a repository, rule or path. Select a row to see its policy, locations and exceptions. **Download JSON** saves the complete result, including rows that the filter hides.

For an example, open `dashboard-demo.html` from the **product-self-check** artifact of the [Product workflow](https://github.com/codehardth/CH-Architecture/actions/workflows/product.yml). The `codehardth/CH-Architecture` row is the check of Product itself. The `demo/*` rows are fixtures that add findings and change a policy on purpose.

## Collect results from GitHub Actions or Azure Pipelines

1. In each repository run `ch-arch check --format json > check.json`, or `ch-arch gate --base "$BASE_SHA" --format json > gate.json` for a pull request. Keep the file and the SHA of the scanned commit as an artifact, even when the command exits with a code other than 0.
2. Download the reports from trusted CI runs into one folder per repository and write `team.json` as shown below. Include the owner or project in each repository name to keep names distinct. Keep every expected repository in the list even when a download fails, so that the dashboard shows the missing file.
3. Enter the actual revision of each repository. For a gate, use the full value of `gate.head`. If a repository has several policies, list every file with the same revision.

```json
{
  "schema": "ch.architecture.team/1",
  "reports": [
    {"repository": "shop/orders", "revision": "release-42", "file": "orders/core.json"},
    {"repository": "shop/orders", "revision": "release-42", "file": "orders/solution.json"},
    {"repository": "shop/catalog", "revision": "70fb15144a43abeb39af08972468a7e0e8bb9462", "file": "catalog/gate.json"}
  ]
}
```

Choose the output format.

```bash
ch-arch dashboard --input team.json > dashboard.html
ch-arch dashboard --input team.json --format json > dashboard.json
```

Upload artifacts in a separate CI step that also runs after a failure, for example with `if: always()` in GitHub Actions or `condition: always()` in Azure Pipelines. Keep the original exit code of each check. Review access before you share the file, because reports contain project names, paths, messages and the reasons for exceptions.

## Read the result

| Item | Meaning |
|---|---|
| Pass, Block, Review, Check failed | Each repository counts once, under the result that needs attention first |
| Check findings | Occurrences found by full scans, using `count` in summarized reports. Policies that cover the same code can count a finding twice |
| PR additions | New findings from `gate.total.added`. A policy change or [guardrail warning](agents.md#guarded-pr-comparison) can require review even with zero additions |
| Dash | No completed report of that kind. Partial results of a failed check appear only in the details |

A pull request that passes can still have existing findings. See `Head` and the number of existing findings in the details. The team and each repository use the same order: `check-failed` (2), `block` (1), `review` (3), then `pass` (0).

<a id="contract"></a>
## Snapshot contract

- A trusted collector supplies one JSON manifest, up to 1 MiB and 1–200 entries. Use distinct JSON files below its directory. Paths use forward slashes without symlinks, absolute paths or dot segments. Limit each report to 16 MiB and all reports together to 64 MiB. Files are UTF-8, with or without a byte order mark, or UTF-16 with one, as Windows PowerShell 5.1 writes them.
- Keep repository names, revision labels and file paths within 256 characters. Supply at most one completed report per repository, operation and policy. An omitted policy means `architecture.yaml`. Gate revisions must match the full head SHA. For checks the collector provides provenance. The CLI cannot verify a check's revision or discover omitted repositories.
- Supported inputs are `ch.architecture/1` JSON from `check` and `gate`. A validation or baseline comparison cannot establish the same coverage. The CLI reads only local inputs. It does not clone repositories, fetch artifacts, execute project code or keep history.
- A malformed or ambiguous manifest produces `DASH001` on stderr and exits 2 without a dashboard. Missing, invalid or incompatible report files produce a visible `DASH002` failure while keeping the other reports available. Fix the listed file or regenerate it with a compatible CLI.
- The output schema is `ch.architecture.dashboard/1`. It includes `status`, `exit`, `reportCount` and `repositories[]` with their source reports. The team and repository fields `findings` and `added` are omitted when no corresponding check or gate completed. Filtering changes only the view.

<a id="accuracy"></a>
## Analyzer accuracy

Compare analyzer builds offline with the [example manifest](../tests/product/accuracy.json). From the repository root, run

```bash
ch-arch dashboard --input tests/product/accuracy.json > accuracy.html
ch-arch dashboard --input tests/product/accuracy.json --format json > results.json
```

Or open `accuracy-demo.html` from the **product-self-check** artifact. Filter by fixture revision, policy or candidate analyzer. The reference stays visible. Printing and **Download JSON** include every benchmark run, even when filters hide all rows. A standalone report returns 0 when rendered successfully, even if a new version missed a violation. It makes no architecture decision. Invalid input returns 2 with `DASH001`.

To include the same panel below the repository list, copy the `accuracy` array into the existing `ch.architecture.team/1` manifest alongside `reports`. The repository verdict, counts and filters stay independent. Team input still requires at least one report. Omitting the array preserves the previous output.

### Preview 1 and the Preview 2 candidate

The [Preview 2 publication](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) is separate from this earlier source comparison. The [second manifest](../tests/product/preview2.json) compares both versions on public controls. Both were built from source for this run, Preview 1 from its tag.

| Controls | Policy | Preview 1 exact | Candidate exact | Preview 1 missed blocks | Candidate missed blocks |
|---|---|---|---|---|---|
| [Synthetic](../research/fcis/poc-14h/README.md) | Strict | 40 / 40 | 40 / 40 | 0 / 13 | 0 / 13 |
| Synthetic | Pragmatic | 40 / 40 | 40 / 40 | 0 / 12 | 0 / 12 |
| [Entity writes](../tests/product/mutation.py) | Strict | 34 / 34 | 34 / 34 | 0 / 34 | 0 / 34 |
| Entity writes | Pragmatic | 25 / 34 | 34 / 34 | 2 / 24 | 0 / 24 |

The entity controls and their expected results were written together with the change, so they show what changed and not how accurate the analyzer is on other code. They contain no clean case. The private replays, labels from domain reviewers and the pilot are still open, so the manifest records the pilot as `undecided`.

To repeat it, pack each revision and pass both package folders. The Synthetic part needs the .NET 11 SDK.

```bash
python3 tests/product/versions.py --before v0.1.0-preview.1 PREVIEW_1_FEED --after candidate CANDIDATE_FEED --revision "DEV-18E controls" > versions.json
ch-arch dashboard --input versions.json > versions.html
```

A standalone manifest can carry an optional `pilot` with a `decision` of `undecided`, `adopt`, `extend` or `stop` and a `reason`. People make this decision. The tool shows it and never derives it from the numbers.

### Prepare evidence

The standalone input has `schema` equal to `ch.architecture.accuracy/1` and an `accuracy` array. Supply 1–200 groups and at most 1,000 runs in total within the 1 MiB manifest limit. Each group names one unique combination of `fixture`, `revision` and `policy`. Pin the fixture and labels together and include the policy revision or hash when it changes. Use distinct analyzer versions or build identifiers within each group. These labels are case-sensitive, trimmed and limited to 256 characters. The collector is responsible for provenance and consistent case selection.

The first entry in `runs` is the reference. Each entry needs `analyzer` and at least one of the following evidence fields. Supply only `analyzer` and an `unavailable` reason for an incomplete run. Keep raw reports and private identifiers out of the manifest.

| Field | Meaning |
|---|---|
| `labels` | Counts for a fixed set of independently reviewed cases, including unflagged cases. Supply all six integer fields below. |
| `unresolved` | Count of unresolved findings across the scan. A warning does not automatically mean a false positive. |
| `performance` | Supply `runner` identifying the machine and protocol, positive `samples`, integer `medianMs` and a nonnegative `medianPeakMiB` for the median of the observed peak RSS values. The value must fit a .NET `decimal` without rounding. |

Use positive `reviewed` and nonnegative counts. `clean` and `requiredBlocks` are disjoint subsets. `exact` counts cases where the entire expected result matched. `falsePositives` counts clean cases that raised an alert. `missedViolations` counts cases requiring a block where no error was emitted, including warnings instead of required errors. The remaining reviewed cases may require a review. A denominator of zero has no rate. Omit evidence that has not been measured.

Standalone output uses `ch.architecture.accuracy-report/1`. Both modes return `accuracy[].runs[]` with the supplied measurements, a `missing` list and, for candidates, absolute `change` values (candidate minus reference). Missing fields stay absent. Zero means measured zero. Label deltas require identical reviewed, clean and required-block counts. Performance deltas require a matching runner. A dash represents unavailable data or a zero denominator. No cross-group totals or thresholds are inferred.

The example separates [40 labeled public controls](../research/fcis/poc-14h/README.md#public-regression) under two policies from [published Phase 1 Domain replay aggregates](../research/fcis/poc-14e/README.md#real-domain-replay). After 14I and After 14J identify the recorded intermediate builds. The replay contributes timing, memory and unresolved counts for three policies. It does not establish accuracy on customer code. These historical results do not measure the currently installed CLI.

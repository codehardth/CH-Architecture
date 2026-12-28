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
| PR additions | New findings from `gate.total.added`. A policy change alone can need review without any addition |
| Dash | No completed report of that kind. Partial results of a failed check appear only in the details |

A pull request that passes can still have existing findings. See `Head` and the number of existing findings in the details. The team and each repository use the same order: `check-failed` (2), `block` (1), `review` (3), then `pass` (0).

<a id="contract"></a>
## Snapshot contract

- A trusted collector supplies one JSON manifest, up to 1 MiB and 1–200 entries. Use distinct JSON files below its directory. Paths use forward slashes without symlinks, absolute paths or dot segments. Limit each report to 16 MiB and all reports together to 64 MiB. Files are UTF-8, with or without a byte order mark, or UTF-16 with one, as Windows PowerShell 5.1 writes them.
- Keep repository names, revision labels and file paths within 256 characters. Supply at most one completed report per repository, operation and policy. An omitted policy means `architecture.yaml`. Gate revisions must match the full head SHA. For checks the collector provides provenance. The CLI cannot verify a check's revision or discover omitted repositories.
- Supported inputs are `ch.architecture/1` JSON from `check` and `gate`. A validation or baseline comparison cannot establish the same coverage. The CLI reads only local inputs. It does not clone repositories, fetch artifacts, execute project code or keep history.
- A malformed or ambiguous manifest produces `DASH001` on stderr and exits 2 without a dashboard. Missing, invalid or incompatible report files produce a visible `DASH002` failure while keeping the other reports available. Fix the listed file or regenerate it with a compatible CLI.
- The output schema is `ch.architecture.dashboard/1`. It includes `status`, `exit`, `reportCount` and `repositories[]` with their source reports. The team and repository fields `findings` and `added` are omitted when no corresponding check or gate completed. Filtering changes only the view.

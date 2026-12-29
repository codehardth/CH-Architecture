# Track existing findings with a baseline

[Getting started in Thai](getting-started.th.md#baseline) · [CLI](cli-reference.md) · [CI/CD](ci-cd.md) · [ภาษาไทย](baseline.th.md)

A baseline lets a team acknowledge existing findings without hiding them from the full report. `check` tells you whether the selected scope meets the rules. `baseline diff` tells you whether anything was added since the snapshot the team reviewed.

```mermaid
flowchart TD
    Inspect["Review the full report and the rules"] --> Create["Run baseline create once"]
    Create --> Diff["Change code, then run baseline diff"]
    Diff -->|Incomplete scan| Repair["Fix the policy or environment"]
    Repair --> Diff
    Diff -->|Additions| Fix["Review the additions and fix the code"]
    Fix --> Diff
    Diff -->|No additions| Clean{"Any old findings fixed?"}
    Clean -->|Yes| Update["Run baseline update and review its diff"]
    Clean -->|No| Keep["Keep the current file"]
```

### Try it on the free shipping example

Use the [Shipping example](getting-started.th.md#demo) in a trial folder without a baseline. Stop after adding the first `UtcNow` read, then follow the steps. The example uses `unresolved: review` and contains only `FC012` findings.

| Step | `check` | existing / added / resolved from `baseline diff` | Exit of diff |
|---|---|---|---|
| Review `FC012`, run `ch-arch baseline create`, then compare with the new file | block | 1 / 0 / 0 | 0 |
| Add a second identical `UtcNow.Day` read in the same method | block | 1 / 1 / 0 | 1 |
| Move both clock reads to the Shell and pass the day in | pass | 0 / 0 / 1 | 0 |
| Run `ch-arch baseline update`, then compare again | pass | 0 / 0 / 0 | 0 |

Every row before the update compares with the same file, so only one old finding counts as resolved. Review `git diff -- architecture.baseline.json` before committing. Leave `--accept-new` out of automated steps, because it also records findings that were just added.

## Finding baselines

Use a baseline to track existing findings while fixing them incrementally. Review the full report before committing a snapshot. Run from a trusted repository root. Each command scans the selected policy again.

```bash
ch-arch check
ch-arch baseline create
ch-arch baseline diff --format json
# After fixing findings
ch-arch baseline update
# Only after reviewing any additions
ch-arch baseline update --accept-new

# Keep a separate file for the solution policy
ch-arch baseline create --policy solution.yaml --baseline solution.baseline.json
ch-arch baseline diff --policy solution.yaml --baseline solution.baseline.json
```

| Command | Effect | Exit on a complete scan |
|---|---|---|
| `create` | Write all current findings, including warnings, to a new file. | 0 |
| `diff` | Compare without writing. | 1 for additions, otherwise 0 |
| `update` | Remove resolved occurrences. Any addition prevents the entire update. | 1 if refused, otherwise 0 |
| `update --accept-new` | Replace the snapshot with the complete current set. | 0 |

The default is `architecture.baseline.json`. A custom path must be a repository-relative `.json` file with existing parents and no symlinks. Write operations use a temporary file in the same directory. The file uses LF and unescaped Unicode on every operating system. An invalid baseline, mismatched policy path, project, solution or rule coverage, incomplete scan or summarized report returns 2 and leaves the snapshot alone. Use separate files for different scopes. When enabling `dependencies` for the first time, review the full scan and create a new snapshot under a different name before replacing the old one. Editing an existing allowlist can change results without changing rule coverage.

A baseline needs every finding listed individually. Its scan and file may each use 64 MiB, compared with 16 MiB for `check`, because each finding also carries its member and digest. A finding in a linked source file outside the repository root returns 2, since its path depends on the checkout.

Use `--format text` (default) or `--format json`. For `baseline diff` you can also request [bounded agent output](agents.md) with `--format llm --include-warnings`. A completed JSON comparison returns `ch.architecture.baseline.result/1` with `scanStatus`, command `exit`, `written`, totals and per-key counts for existing, added and resolved occurrences. Creation compares against an empty set. Errors use the usual `ch.architecture/1` check-failed report. A successful write can record a blocking scan. **The baseline never changes the exit code or diagnostics of `ch-arch check`.**

### How matching works

The versioned `ch.architecture.baseline/1` file stores sorted keys and positive counts. A source key includes the rule, severity, physical repository-relative file, containing member and a SHA-256 digest of the file, analyzer reason and detail. Line numbers, columns, compiler display mappings and timestamps do not enter the key. Nor do whitespace, line endings and comments inside the target of a write. Moving a finding to another member or file, changing its operation detail or renaming its owner can produce a removal and addition. Identical operations inside one member share a count. For example, adding a second clock read leaves one existing and one added. Replacing one identical occurrence with another inside that member is indistinguishable.

Dependency findings use the source and target project paths. For cycles, a baseline records every reference between two projects of the same group, instead of the one example path in `check`. A new cycle therefore always adds a finding, even beside or inside an existing one, and removing a reference never does. Unmatched entity names include the reason. Each unaccepted generator is one review item with a digest of its operations. Accepted generators stay outside the finding set.

Review policy edits alongside changes to the baseline. Changing the rules in place can change which findings appear. Local comparison uses the file in the working tree. To compare committed changes independently of the baseline file, use the [pull request gate](ci-cd.md#pull-request-gate).

<a id="preview-2"></a>
## Review a Preview 2 upgrade

Keep the source and policy fixed when comparing package pairs. On the upgraded checkout run `ch-arch baseline diff --format json`. Under Pragmatic an eligible inherited write can change from FC012 to FC012M. Certain [compound writes](diagnostics.md#writes) can move in the other direction. A changed rule can appear as one removal and one addition. Inspect the member, operation and category before accepting either change.

Preview 2 pairs moved findings in `gate` only. A method signature change can produce an addition in `baseline diff` or prevent a routine `baseline update`. Keep a copy of the old snapshot and inspect the diff. Avoid using `--accept-new` in automation.

# Adopt CH.Architecture in an existing project

[ภาษาไทย](adoption.th.md) · [Worked example](examples.md) · [CLI](cli-reference.md) · [Packaged regression test](../tests/product/adoption.py)

Start in a trusted repository root with the installed CLI and a single-target SDK-style C# project. MSBuild can run project code, restore packages and write build outputs. With a local tool manifest, use `dotnet tool run ch-arch` for each command.

## 1. Assess and scan

```sh
ch-arch adopt --project Shop.Domain.csproj --format html > adoption.html
ch-arch adopt --project Shop.Domain.csproj --format json > adoption.json
```

Open the offline HTML to inspect the framework, direct Release project references, analyzer version, policy, groups of findings and entity evidence. The report downloads the same `ch.architecture/adoption/1` JSON. Each group and entry shows the rule with its category, for example `FC012 · clock-read` or `FC012 · self-write`, because the rule alone does not say what to fix. `categories` counts each kind when one entry holds several. See [what the write categories mean](diagnostics.md#writes). The tool runs both analyzers in a single compilation. The selected project needs an available MSBuild import slot (`CustomAfterMicrosoftCSharpTargets` or `CustomAfterMicrosoftCommonTargets`). If both are occupied, the command stops. A missing default policy means Strict with unresolved findings sent to review. Before installation, the CLI loads a temporary copy of the matching purity analyzer. It does not add a reference to the project.

The import applies to the selected project. Referenced projects can keep their own custom targets. If a scan fails, inspect the diagnostics for source locations and expired exceptions.

The command returns the full scan decision even after an approved write. Exit 0 means pass, 1 block, 2 incomplete or refused, 3 review. For a completed scan check `baseline.written` to see whether the tool created a file. A full scan can legitimately block on existing debt.

## 2. Review the policy

If setup is missing, review the changes that [init](cli-reference.md) makes, then run it explicitly. Skip initialization for a configured project. Use `--policy` to select an existing alternate fcis-core policy for this project.

```sh
ch-arch init --template fcis --project Shop.Domain.csproj
ch-arch adopt --project Shop.Domain.csproj --entity Shop.Stock --format json
```

Strict is the default. If considering Pragmatic, inspect `discovery.proposal.diff` and the [discovery evidence](discovery.md). A high score does not approve a type. `review` names the decision that is still open. Repeat `--entity` for multiple candidates. The scan and exit code still represent the current policy. The report with a proposal contains the policy text including comments. Protect it accordingly.

The `impact` section applies both policies to that one scan, so every difference comes from the policy.

| Field | Meaning |
|---|---|
| `current`, `proposed` | Profile, verdict and counts. `blocking` includes warnings when the policy sets `unresolved: block`. `unresolved` counts every FC012U. `review` holds the rest, such as FC012M, generators and names without effect |
| `changes` | Each finding whose severity changes, with both rules, the location and the reason |
| `added`, `removed` | Findings that appear or disappear, for example because a time-limited exception starts to match |
| `unchanged` | Findings that keep their rule and severity |
| `entities` | For each selected type, the writes that move to review, the findings that a matching exception removes, and what still blocks or stays unresolved inside it |

A selection that moves and removes nothing has no benefit, so leave that type out. Clock reads, ID generation and writes to other objects keep blocking inside an approved entity. The comparison changes no project file, policy or baseline.

To decline, omit the selection on the next run. To accept, use the exact command in `nextSteps` with the reviewed policy digest. Only `discover` can apply this selection. Pragmatic sends eligible direct self-writes for review and makes ordinary builds advisory. Enforce with `check`.

```sh
ch-arch discover --project Shop.Domain.csproj --entity Shop.Stock --approve REVIEWED_POLICY_DIGEST
ch-arch check
```

## 3. Review the first baseline

```sh
ch-arch adopt --project Shop.Domain.csproj --format json
```

The [baseline](baseline.md) preview groups identical findings and retains their counts. For a first scan `pending` means occurrences awaiting review. Nothing is counted as a new violation yet. The tool offers a baseline digest only when there is a matching installed analyzer, a policy and no entity selection or existing snapshot.

Once you have reviewed every identity in `baseline.changes`, replace the placeholder with `baseline.approval` from that scan. If you specified `--policy` or `--baseline`, keep those options unchanged throughout.

```sh
ch-arch adopt --project Shop.Domain.csproj --approve-baseline REVIEWED_BASELINE_DIGEST
ch-arch baseline diff
```

The CLI checks the approval against the tool version, project and policy bytes, compiler source digest, assessment, destination and exact snapshot. A stale approval stops before the ordinary baseline scan.

For a matching approval, the ordinary baseline scan must reproduce the same findings and counts. Both builds must also agree on the target framework, assembly name, compilation constants, direct project reference paths and the paths and contents of MSBuild `Compile` items. A conditional target that excludes a file from only one build will prevent creation even if both scans report zero findings.

Repository permissions and code review still govern approval. An existing file always uses comparison mode. Use the separate baseline workflow to review removals. Adoption never updates an existing snapshot.

## 4. Gate changes in CI

Commit the reviewed project configuration, policy and snapshot. For the next PR, fetch complete history and use the full target and proposed commit hashes in the [PR gate](ci-cd.md#pull-request-gate).

```sh
ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA"
```

The gate compares committed snapshots against the merge base independently of the saved baseline. For example, fixing an old GUID generator while adding a write to a caller-owned list gives one resolution and one addition. The gate blocks the new external mutation even if the total finding count stays constant.

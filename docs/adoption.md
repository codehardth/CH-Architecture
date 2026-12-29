# Adopt CH.Architecture in an existing project

[ภาษาไทย](adoption.th.md) · [CLI](cli-reference.md) · [Packaged regression test](../tests/product/adoption.py)

Start in a trusted repository root with the installed CLI and a single-target SDK-style C# project. MSBuild can run project code, restore packages and write build outputs. With a local tool manifest, use `dotnet tool run ch-arch` for each command.

## 1. Assess and scan

```sh
ch-arch adopt --project Shop.Domain.csproj --format html > adoption.html
ch-arch adopt --project Shop.Domain.csproj --format json > adoption.json
```

Open the offline HTML to inspect the framework, direct Release project references, analyzer version, policy, groups of findings and entity evidence. The report downloads the same `ch.architecture/adoption/1` JSON. The tool runs both analyzers in a single compilation. The selected project needs an available MSBuild import slot (`CustomAfterMicrosoftCSharpTargets` or `CustomAfterMicrosoftCommonTargets`). If both are occupied, the command stops. A missing default policy means Strict with unresolved findings sent to review. Before installation, the CLI loads a temporary copy of the matching purity analyzer. It does not add a reference to the project.

The command returns the full scan decision even after an approved write. Exit 0 means pass, 1 block, 2 incomplete or refused, 3 review. For exit 2, inspect the error report. For a completed scan check `baseline.written` to see whether the tool created a file. A full scan can legitimately block on existing debt.

## 2. Review the policy

If setup is missing, review the changes that [init](cli-reference.md) makes, then run it explicitly. Skip initialization for a configured project. Use `--policy` to select an existing alternate fcis-core policy for this project.

```sh
ch-arch init --template fcis --project Shop.Domain.csproj
ch-arch adopt --project Shop.Domain.csproj --entity Shop.Stock --format json
```

Strict is the default. If considering Pragmatic, inspect `discovery.proposal.diff` and the [discovery evidence](discovery.md). Repeat `--entity` for multiple candidates. The scan still represents the current policy. The report with a proposal contains the policy text including comments. Protect it accordingly.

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

Approval also runs the ordinary baseline scan to verify the same identities and counts. It checks the CLI version, project and policy bytes, compiler source digest, assessment, destination and exact snapshot. A stale digest refuses the write. Approval identifies a preview and does not replace repository access controls. An existing file always uses comparison mode. Use the separate baseline workflow to review removals. Adoption never updates an existing snapshot.

## 4. Gate changes in CI

Commit the reviewed project configuration, policy and snapshot. For the next PR, fetch complete history and use the full target and proposed commit hashes in the [PR gate](ci-cd.md#pull-request-gate).

```sh
ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA"
```

The gate compares committed snapshots against the merge base independently of the saved baseline. For example, fixing an old GUID generator while adding a write to a caller-owned list gives one resolution and one addition. The gate blocks the new external mutation even if the total finding count stays constant.

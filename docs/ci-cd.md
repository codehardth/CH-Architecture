# Check architecture in CI/CD

[Install in Thai](getting-started.th.md#install) · [CLI](cli-reference.md) · [Baselines](baseline.md) · [Build and release the packages](product.md) · [ภาษาไทย](ci-cd.th.md)

These examples are for application repositories that the team trusts. They use Linux, Bash and a .NET SDK that matches the application. Review policy and tool manifest changes together with the code. MSBuild can run project code, so build untrusted contributions on a separate runner and keep credentials out of that build.

## Consumer CI

Use a successful main build or approved release. Configure the same trusted NuGet feed for tool installation and project restore.

| Feed | Source | `version` |
|---|---|---|
| Workflow artifact | Its extracted folder, available on every machine and runner | `version` in `manifest.json` |
| GitHub Packages, after the first release | `https://nuget.pkg.github.com/codehardth/index.json` with a token | The version listed on the package page, the same for both packages |

### GitHub Packages access

GitHub Packages [requires a token to install NuGet packages](https://docs.github.com/en/packages/working-with-a-github-packages-registry/working-with-the-nuget-registry), including public ones. On a developer machine, use a personal access token (classic) with only the `read:packages` scope. The account also needs read access to both packages while they are private.

Add the source to the `packageSources` section of the consumer's `NuGet.Config` and commit it without credentials.

```xml
<add key="ch_arch" value="https://nuget.pkg.github.com/codehardth/index.json" />
```

Supply the token through the [environment variable that NuGet reads for this source](https://learn.microsoft.com/en-us/nuget/consume-packages/consuming-packages-authenticated-feeds). The suffix must match the source key exactly. NuGet ignores a misspelled name or malformed value without a message, and restore then fails with 401.

```bash
read -rsp "Token: " token
export NuGetPackageSourceCredentials_ch_arch="Username=YOUR_GITHUB_LOGIN;Password=$token"
```

### Install and initialize

Set `version` in the current shell. For a workflow artifact with the source already configured, run the following line. For GitHub Packages use the exact version on the package page instead.

```bash
version=$(python3 -c 'import json,sys; print(json.load(open(sys.argv[1]))["version"])' "$HOME/ch-product/manifest.json")
```

```bash
# Once in the consumer repository, create a tool manifest if missing.
dotnet new tool-manifest
dotnet tool install --local CH.Architecture --version "$version"
dotnet tool run ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
```

Commit the tool manifest, analyzer reference, policy and any updated lock files. On each build run the following from the consumer root and retain the report even on failure.

```bash
dotnet tool restore
dotnet tool run ch-arch check --format sarif > architecture.sarif
```

### GitHub Actions

This workflow checks the default Core policy on every pull request and every push to `main`. It collects both reports and keeps the exit code when a check blocks. `check` reports all findings, so a project that still has old ones should run the [gate](#pull-request-gate) on pull requests instead. It assumes the GitHub Packages source above. In another repository, `GITHUB_TOKEN` works only after a package administrator adds that repository under **Manage Actions access** for both packages. Otherwise store a `read:packages` token as a secret and use it instead. Code in a pull request runs in the same job as this token, so keep the `pull_request` trigger only where the team trusts everyone who can open one.

```yaml
name: Check Core
on:
  pull_request:
  push:
    branches: [main]
  workflow_dispatch:
jobs:
  architecture:
    runs-on: ubuntu-latest
    permissions:
      contents: read
      packages: read
    env:
      NuGetPackageSourceCredentials_ch_arch: Username=${{ github.actor }};Password=${{ secrets.GITHUB_TOKEN }}
    steps:
      - uses: actions/checkout@v4
        with:
          persist-credentials: false
      - uses: actions/setup-dotnet@v4
        with:
          dotnet-version: '10.0.x'
      - run: dotnet tool restore
      - name: Check Core
        shell: bash
        run: |
          json=0
          sarif=0
          dotnet tool run ch-arch check --format json > architecture.json || json=$?
          dotnet tool run ch-arch check --format sarif > architecture.sarif || sarif=$?
          if [ "$json" -ne "$sarif" ]; then exit 2; fi
          exit "$json"
      - uses: actions/upload-artifact@v4
        if: always()
        with:
          name: architecture-reports
          path: |
            architecture.json
            architecture.sarif
```

Exit codes are 0 for pass, 1 for block, 2 for an incomplete check and 3 for review. A version mismatch requires repairing the tool and analyzer pair before relying on the result.

### Azure Pipelines

This example uses Azure DevOps Services with a Linux agent that can reach the feed and a local tool manifest in the repository. For a workflow artifact, make the extracted package folder available and configure it as a NuGet source on the agent before restoring. For a private feed, set up authentication through your team's usual method. Replace `Shop.slnx` with the real name. The job checks both policies and keeps a separate JSON report for each, even when a check blocks.

```yaml
pool:
  vmImage: ubuntu-latest
steps:
  - checkout: self
    persistCredentials: false
  - task: UseDotNet@2
    inputs:
      packageType: sdk
      version: '10.0.x'
  - bash: |
      set -eu
      mkdir -p reports
      dotnet tool restore
      dotnet restore Shop.slnx -m:1
      core=0
      graph=0
      dotnet tool run ch-arch check --format json > reports/core.json || core=$?
      dotnet tool run ch-arch check --policy solution.yaml --format json > reports/solution.json || graph=$?
      for code in "$core" "$graph"
      do
        case "$code" in
          0|1|3) ;;
          *) exit 2 ;;
        esac
      done
      for code in 1 3
      do
        if [ "$core" = "$code" ] || [ "$graph" = "$code" ]; then exit "$code"; fi
      done
      exit 0
    displayName: Check Core and solution
  - task: PublishPipelineArtifact@1
    condition: succeededOrFailed()
    inputs:
      targetPath: '$(System.DefaultWorkingDirectory)/reports'
      artifact: architecture-reports
```

With several policies, let an incomplete check take precedence over a block, and a block over a review. For example, if Core returns 3 and the solution returns 1, stop with 1. If the restore fails, there is no CLI report yet. See [installing the SDK](https://learn.microsoft.com/en-us/azure/devops/pipelines/tasks/reference/use-dotnet-v2) and [publishing a pipeline artifact](https://learn.microsoft.com/en-us/azure/devops/pipelines/tasks/reference/publish-pipeline-artifact-v1).

Both examples are YAML to adapt in an application repository. They are separate from this project's [package workflow](../.github/workflows/product.yml).

## Choose the team's criteria

```mermaid
flowchart TD
    Start["Restore the tool and dependencies"] --> C["Check Core"]
    Start --> S["Check the solution"]
    C --> Reports["Keep the report and exit code of both"]
    S --> Reports
    Reports -->|Any exit 2| Stop["Inspect the policy and environment"]
    Reports -->|Both complete| Choice{"Most urgent result"}
    Choice -->|1| Fix["Fix the violation"]
    Choice -->|3| Review["Ask a person to review"]
    Choice -->|0 for both| Next["Run the next tests"]
```

- For a new system, require `check` to pass. The examples above fail the step on every nonzero code, including `review`.
- When fixing an existing system gradually, keep the full report and run [baseline diff](baseline.md) as a separate step to track additions since the snapshot. Never run `baseline update --accept-new` automatically in CI.
- A baseline result depends on the file in the checkout, so review changes to the policy and the snapshot. To check only what a pull request adds, use the [gate](#pull-request-gate).

## Pull request gate

Suppose a pull request branched from `main` at A. Someone then added B to `main`, and the author pushed C to the pull request. Pass B as `--base` and C as `--head`. The tool finds A and compares A with C, which separates the pull request from later work on `main`.

```mermaid
flowchart TD
    A["A · branch point"] --> B["B · tip of main"]
    A --> C["C · tip of the pull request"]
    B -->|base| Find["Find the merge base"]
    C -->|head| Find
    Find --> Old["Scan A with A's policy"]
    C --> New["Scan C with C's policy"]
    Old --> Diff["Compare findings and policies"]
    New --> Diff
    Diff --> Result["Pull request result and exit code"]
```

| What to check | Command | Evidence |
|---|---|---|
| Every finding in the current code | `check` | Local files, including uncommitted changes |
| Additions since the snapshot the team recorded | `baseline diff` | Local files and the selected snapshot |
| Additions in a pull request | `gate` | Fresh scans of two commits, ignoring allowances in a baseline |

Run the installed tool from a Git repository root. `--base` is a commit on the target branch, normally its tip. `gate` scans the merge base of that commit and the head, so later work on the target branch is never attributed to the pull request.

```bash
BASE_SHA=$(git rev-parse origin/main)
ch-arch gate --base "$BASE_SHA"
ch-arch gate --base "$BASE_SHA" --policy solution.yaml --format json
```

For CI, supply full commit IDs from the trusted event. Fetch the full history first, for example with `fetch-depth: 0` in `actions/checkout`, because a shallow clone has no merge base. A merge result and the contributor's head can differ, so pass the intended head explicitly.

```bash
ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA" --format sarif > gate.sarif
```

The CLI compares the trees of the merge base and the head. It resolves the default head to the current commit once. It reads Git blobs into fresh directories and runs the same installed checker on each. Local edits, the staging area, untracked files, export filters and allowances in a PR's baseline do not supply the comparison evidence. No baseline file is required or updated.

The solution profile restores packages in each snapshot before evaluating it, because packages can add project references. A failed restore returns 2. The exception is a project cycle, which NuGet cannot restore. A new cycle still returns 1.

Each commit is scanned with its own copy of the selected policy. If the bytes differ, including comments and line endings, the result contains a `GATE003` warning and requires `review` unless a new violation blocks or the scan fails. This lets one commit add a project together with its policy entry. A looser policy can hide additions and a stricter one can report existing code as added, so review the policy diff. A policy missing from either commit returns 2. Use `check` in the pull request that introduces it.

A finding counts as moved, and not as added, when the same rule and operation disappears elsewhere and either the file or the containing member is unchanged. This covers renaming a file, or changing the name or signature of a method. Changing both at once gives an addition. Replacing a violation with an identical one in the same file also counts as moved. `baseline diff` does not pair moved findings.

| Exit | Status | Meaning |
|---|---|---|
| 0 | `pass` | No added occurrences and the same policy, even if old findings remain. |
| 1 | `block` | Added errors or new warnings covered by `unresolved: block`. |
| 2 | `check-failed` | Invalid Git input, missing policy, different profile, failed restore or incomplete scan. |
| 3 | `review` | Only new warnings requiring review, or a changed policy without new errors. |

Text, JSON and SARIF show only additions, and `GATE003` if it applies, after a complete comparison. JSON uses `operation: gate` and a `gate` object with `base` (the scanned merge base), `requestedBase`, `head`, `baseStatus`, `headStatus`, `total` (existing, added, resolved), `moved` and `policyChanged`. Moved findings are outside the totals. SARIF stores that object under `runs[0].properties.gate`. For example, an old error and one new review warning give a head scan of `block` and a gate verdict of `review`. An incomplete comparison returns diagnostics and empty coverage. Use `check` for a full report. The [baseline identity rules](baseline.md#how-matching-works) apply, including duplicate counts and individual edges in cycles. Locations for identical occurrences are examples, since their exact correspondence is unknowable.

Use a trusted tool installation and a disposable build environment without credentials for executing project code. MSBuild runs for both revisions. Temporary directories separate inputs but provide no process isolation. Allow space for both trees and build outputs. Both commits must work with the installed tool and matching analyzer version. Gate requires ordinary tracked files with UTF-8 paths. Symlinks, submodules, paths with control characters, backslashes or colons, and builds that depend on Git metadata or checkout filters are unsupported. Make package feeds and SDKs available from the temporary builds. `GATE001` identifies a Git input problem and includes Git's own error. `GATE002` identifies a missing policy or a scope mismatch. `GATE003` reports a changed policy.

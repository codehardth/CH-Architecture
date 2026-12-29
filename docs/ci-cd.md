# Check architecture in CI/CD

[Install in Thai](getting-started.th.md#install) · [CLI](cli-reference.md) · [Baselines](baseline.md) · [Build and release the packages](product.md) · [ภาษาไทย](ci-cd.th.md)

Start with the [reusable templates](#reusable-consumer-templates) for GitHub Actions and Azure DevOps Services, or [write your own job](#consumer-ci). Both are for application repositories that the team trusts. They use Linux, Bash and a .NET SDK that matches the application. Review policy and tool manifest changes together with the code. MSBuild can run project code, so build untrusted contributions on a separate runner and keep credentials out of that build.

## Reusable consumer templates

The [GitHub reusable workflow](../.github/workflows/ch-architecture.yml) and [Azure Pipelines job template](../ci/azure-pipelines.yml) install a matched CLI and analyzer from a trusted **CH-Architecture-product** artifact. These templates consume a workflow artifact even when a tagged package pair is available. Both templates are self-contained on hosted Ubuntu. The caller needs a committed policy and a buildable checkout. For Core checks, pin the same analyzer version in the project. Solution checks use the CLI alone.

1. Pick the [Preview 2 run](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) or a successful product workflow run on a reviewed `main` commit. Record its numeric run ID and the **Consumer manifest SHA-256** shown in the pack job summary. For an earlier artifact, run `sha256sum manifest.json` on a trusted extracted copy. Use the file hash, not the ZIP digest.
2. Store the run ID and lowercase digest as trusted CI variables. Keep the pin independent of the download. Set the secret `CH_PRODUCT_TOKEN` to a token with Actions read access to the product repository for cross-repository downloads. Only the download step receives it. Never pass a privileged token to builds of untrusted PRs.
3. Copy the chosen YAML file to the same path in the consumer repo, or reference a reviewed revision as described below. Configure a required job and retain the report artifact. For the first PR introducing a policy, set `mode: check`. Switch to `auto` once the policy exists on the target branch.

| GitHub input | Azure parameter | Default and effect |
|---|---|---|
| `product-run` | `productRun` | Required. Numeric GitHub run ID or `current` for an upstream artifact. |
| `manifest-sha256` | `manifestSha256` | Required. Verifies the manifest before checking both package hashes and installing the CLI. |
| `policy` | `policy` | `architecture.yaml`. Set `solution.yaml` for a separate solution policy. |
| `mode` | `mode` | `auto` uses `gate` for PRs and the GitHub merge queue. Branch builds use `check`, or `baseline` when that input is set. Set `check`, `gate` or `baseline` to force one. |
| `baseline` | `baseline` | Empty. Path of a committed [baseline](baseline.md#finding-baselines). Branch builds then run `baseline diff` and fail only for additions. |
| `allow-review` | `allowReview` | `false`. With `true`, exit 3 passes with a warning. See [results that need a review](#results-that-need-a-review). |
| `format` | `format` | `json` or `sarif`. A single scan produces the selected report. |
| `dotnet-version` | `dotnetVersion` | `10.0.x`. Choose an SDK compatible with the consumer. |
| `artifact-name` | `artifactName` | `architecture-report`. Give every invocation in one run a distinct name. |
| secret `nuget-credentials` | `setupSteps` | Optional access to [private NuGet feeds](#private-nuget-feeds). |

The scan step preserves the [CLI verdict](#pull-request-gate). A block (1), incomplete scan (2) or, by default, a review (3) fails the job. The log lists up to 20 findings, errors first, and GitHub also shows them in the job summary. The artifact keeps `exit-code.txt`, `manifest.json` and the full `architecture.json` or `architecture.sarif` even on failure. A baseline comparison is always JSON. Setup, a failed solution restore or missing PR metadata can fail before a report exists. Incomplete PR metadata never falls back to a full check. SARIF stays in the artifact. No repository write permissions are needed.

Both templates download the official artifact using GitHub CLI, verify it and populate an isolated NuGet cache before checking out the consumer without persisted credentials. Use a disposable runner. The scan executes project code and requires access to the project's other dependencies. Review CI definition changes independently. For a solution policy, `check` and `baseline` first restore the solution, because MSBuild silently skips references added by packages that are not restored. A failed restore returns 2, unless the scan finds a project cycle, which NuGet cannot restore. `gate` restores both of its snapshots itself.

Where PRs cannot receive secrets, supply the verified pair from an upstream job in the same pipeline with `product-run: current` or `productRun: current`. Publish the three files at the root of an artifact named `CH-Architecture-product`, keep the trusted digest, omit the product token and declare the producer in GitHub `needs` or Azure `dependsOn`. Mirror an approved artifact before its retention period expires.

### Projects with existing findings

Run `check` locally, review the findings and commit a [baseline](baseline.md#finding-baselines). Set `baseline: architecture.baseline.json` in the template call. PRs and the merge queue still use `gate`, which ignores the baseline. Builds of `main` then fail only when something was added since the baseline.

### Results that need a review

`gate` returns 3 when a PR changes the policy or adds a warning. A required job then blocks the merge even after someone has reviewed the change. Set `allow-review: true` on GitHub or `allowReview: true` on Azure to pass with a warning instead. `exit-code.txt` still records 3. The template cannot tell whether anyone looked, so first require an approval for the policy files, with [CODEOWNERS](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/about-code-owners) on GitHub or [required reviewers](https://learn.microsoft.com/en-us/azure/devops/repos/git/branch-policies#automatically-include-code-reviewers) on Azure Repos. The option covers every result with exit 3, including `FC012U` findings under `unresolved: review`.

### Private NuGet feeds

On GitHub, store one line for each source in a secret and pass it as `nuget-credentials`. The name must match the source key in the project's `NuGet.Config` and use only letters, digits and underscores.

```text
team_feed=Username=ci;Password=<read-only token>
```

On Azure, pass `setupSteps`. They run after checkout and before the scan.

```yaml
      setupSteps:
        - task: NuGetAuthenticate@1
```

The project's build code can read these credentials, so use a token that can only read packages. GitHub does not pass secrets to PRs from forks.

### Call the template from GitHub Actions

Save this caller as `.github/workflows/architecture.yml` after copying the reusable workflow. For shared distribution, replace the local `uses` path with `codehardth/CH-Architecture/.github/workflows/ch-architecture.yml@<full-reviewed-commit>` using a literal SHA. Enable [reusable workflow access](https://docs.github.com/en/actions/how-tos/reuse-automations/reuse-workflows) for private repositories.

```yaml
name: Architecture
on:
  pull_request:
  merge_group:
  push:
    branches: [main]
permissions:
  contents: read
  actions: read
jobs:
  architecture:
    uses: ./.github/workflows/ch-architecture.yml
    with:
      product-run: ${{ vars.CH_PRODUCT_RUN }}
      manifest-sha256: ${{ vars.CH_MANIFEST_SHA256 }}
    secrets:
      product-token: ${{ secrets.CH_PRODUCT_TOKEN }}
```

On [pull_request events](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#pull_request), the template passes the event's base and head SHAs to `gate` with full history. For `merge_group` it uses the merge queue's own SHAs. It also accepts `push`, `schedule` and `workflow_dispatch`, and returns 2 for any other event. For example, `pull_request_target` checks out the base branch, so its result would say nothing about the PR. The [product workflow](../.github/workflows/product.yml) demonstrates the same-run artifact path.

### Call the template from Azure DevOps

Copy [ci/azure-pipelines.yml](../ci/azure-pipelines.yml) into the consumer and include it as a job template in the root `azure-pipelines.yml`. Define `CH_PRODUCT_RUN`, `CH_MANIFEST_SHA256` and the secret `CH_PRODUCT_TOKEN` in pipeline settings. For a shared template, declare a [repository resource](https://learn.microsoft.com/en-us/azure/devops/pipelines/process/templates#store-templates-in-other-repositories) pinned to a reviewed revision and use `ci/azure-pipelines.yml@architecture` with that alias.

```yaml
trigger:
  branches:
    include: [main]
jobs:
  - template: ci/azure-pipelines.yml
    parameters:
      productRun: '$(CH_PRODUCT_RUN)'
      manifestSha256: '$(CH_MANIFEST_SHA256)'
      jobName: Architecture
      format: sarif
```

For Azure Repos, add this pipeline to the target branch's **Build validation** policy. The job checks that the current commit equals `Build.SourceVersion`, has two parents, and that its second parent equals [System.PullRequest.SourceCommitId](https://learn.microsoft.com/en-us/azure/devops/pipelines/build/variables). The first parent supplies the target SHA. Missing or ambiguous metadata returns 2. On repeated calls, vary both `jobName` and `artifactName`. Use the literal `current` at template expansion time for an upstream pipeline artifact.

## Consumer CI

Use this setup to write your own job or install from a package feed. Otherwise, start with the [reusable templates](#reusable-consumer-templates).

Use a successful main build or approved release. Configure the same trusted NuGet feed for tool installation and project restore.

| Feed | Source | `version` |
|---|---|---|
| Workflow artifact | Its extracted folder, available on every machine and runner | `version` in `manifest.json` |
| GitHub Packages · [Preview 2](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) | `https://nuget.pkg.github.com/codehardth/index.json` with a token | The version listed on the package page, the same for both packages |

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

The two examples in this section are YAML to adapt in an application repository. They are separate from this project's [package workflow](../.github/workflows/product.yml).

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

- For a new system, require `check` to pass. The examples above fail the step on every nonzero code, including `review`. The templates can [accept a review with a warning](#results-that-need-a-review).
- When fixing an existing system gradually, keep the full report and run [baseline diff](baseline.md) as a separate step to track additions since the snapshot, or set `baseline` in the [template](#projects-with-existing-findings). Never run `baseline update --accept-new` automatically in CI.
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
| 0 | `pass` | No additions, policy change or guardrail warnings. Old findings can remain. |
| 1 | `block` | Added errors or new warnings covered by `unresolved: block`. |
| 2 | `check-failed` | Invalid Git input, missing policy, different profile, failed restore or incomplete scan. |
| 3 | `review` | Review warnings, changed policy or guardrail warnings without a block. |

A complete comparison reports additions and applicable control warnings (`GATE003`, plus `GATE004` and `GATE005` with `--guardrails`). JSON uses `operation: gate` and a `gate` object with `base` (the scanned merge base), `requestedBase`, `head`, `baseStatus`, `headStatus`, `total` (existing, added, resolved), `moved` and `policyChanged`. Moved findings are outside the totals. SARIF stores that object under `runs[0].properties.gate`. For example, an old error and one new review warning give a head scan of `block` and a gate verdict of `review`. An incomplete comparison returns diagnostics and empty coverage. Use `check` for a full report. The [baseline identity rules](baseline.md#how-matching-works) apply, including duplicate counts and individual edges in cycles. Locations for identical occurrences are examples, since their exact correspondence is unknowable.

Use a trusted tool installation and a disposable build environment without credentials for executing project code. MSBuild runs for both revisions. Temporary directories separate inputs but provide no process isolation. Allow space for both trees and build outputs. Both commits must work with the installed tool and matching analyzer version. Gate requires ordinary tracked files with UTF-8 paths. Symlinks, submodules, paths with control characters, backslashes or colons, and builds that depend on Git metadata or checkout filters are unsupported. Make package feeds and SDKs available from the temporary builds. `GATE001` identifies a Git input problem and includes Git's own error. `GATE002` identifies a missing policy or a scope mismatch. `GATE003` reports a changed policy.

### Guardrails for a required job

The reusable templates run the standard gate. To check protected files and potential suppressions too, run the following command in a separate required step with the same trusted tool and full history. Use a reviewed revision of the job definition. Store the JSON even on nonzero exits.

```bash
rc=0
ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA" --guardrails --format json > guarded.json || rc=$?
exit "$rc"
```

Use `--protect path/to/custom.json` for additional exact paths. A change to a protected file (GATE004) or a possible suppression (GATE005) can produce `review` with `gate.total.added` equal to 0 and `policyChanged` false. A block still takes precedence. Use the exit code for the job and [review the diagnostic](agents.md#guarded-pr-comparison) before approving changes.

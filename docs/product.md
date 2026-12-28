# Building and releasing CH.Architecture

[Roadmap](../README.md#product-development) · [Install and try the CLI in Thai](getting-started.th.md) · [Product workflow](../.github/workflows/product.yml)

Choose a C# solution dependency check or a single Core purity check. MSBuild can execute project code. Run checks only in an appropriate build environment.

| Source | Responsibility |
|---|---|
| [Core](../src/product/Core/) | Compare finding counts, find project cycles, match allowed project paths and decide pass, review, block or check failure from supplied evidence. No filesystem, process or network access. |
| [Cli](../src/product/Cli/) | Initialize the project, read YAML, invoke the compiler and render text, JSON or SARIF. Ships the Core assembly inside the `CH.Architecture` tool. |
| [Purity](../src/product/Purity/) | Package the [shared analyzer sources](../src/CH.Purity/) and MSBuild targets as `CH.Architecture.Purity`. The analyzer also checks the product Core. |

The POC directories retain their own experiments and evidence. Changes to promoted behavior need product tests. The build copies only the product and shared analyzer sources into a temporary directory.

## Build and test

Use a clean Git checkout on Linux, Python 3.12, .NET SDK 10.0.1xx and 11.0.101 in one installation, and access to NuGet for locked restore. Run from the repository root. Pick an empty output directory and a fresh build number for each package pair.

```bash
python3 eng/release.py pack ../ch-feed --build 123.1
python3 eng/release.py verify ../ch-feed --build 123.1
python3 tests/product/test_release.py ../ch-feed
```

The script builds the analyzer with SDK 10 first, then the CLI and Core with SDK 11 for C# 15. Both packages target .NET 10. A disposable Core build must reject an injected clock read with FC012. The feed contains two `.nupkg` files and a `manifest.json` with version, Git HEAD, SDK versions and SHA-256 checksums. The hashes detect changes relative to the manifest. Obtain the entire artifact from a trusted run.

Run each consumer test with its indicated SDK available in isolation. CI uses separate jobs and downloads the same **CH-Architecture-product** artifact into both. The CORE05 replay covers suppressed findings, disabled or removed analyzers, generated code and malformed policies. POC-14B covers entity mutation profiles and POC-14D covers Central Package Management. All three install the product packages from the feed.

```bash
# SDK 11
python3 tests/product/consumer.py ../ch-feed 11
python3 tests/product/solution.py ../ch-feed 11
python3 tests/product/baseline.py ../ch-feed 11
python3 tests/product/gate.py ../ch-feed 11
python3 research/core/poc-core05/verify.py --feed ../ch-feed
python3 research/fcis/poc-14b/compare.py --feed ../ch-feed
# SDK 10 only
python3 tests/product/consumer.py ../ch-feed 10
python3 tests/product/solution.py ../ch-feed 10
python3 tests/product/baseline.py ../ch-feed 10
python3 tests/product/gate.py ../ch-feed 10
python3 research/fcis/poc-14d/verify.py --feed ../ch-feed
```

## Editor and validation

Use the [v1 JSON Schema](../src/product/schemas/architecture.v1.schema.json) bundled with your installed CLI. With a local tool manifest run these commands from the consumer root.

```bash
dotnet tool run ch-arch schema > architecture.schema.json
dotnet tool run ch-arch validate
dotnet tool run ch-arch validate --policy ci/core.yaml --format json
```

The last command assumes you have a second policy. In VS Code install **YAML by Red Hat** (`redhat.vscode-yaml`). Add this comment at the top of `architecture.yaml` for offline completion, descriptions and diagnostics.

```yaml
# yaml-language-server: $schema=./architecture.schema.json
```

The comment resolves relative to the YAML file. For `ci/core.yaml` use `../architecture.schema.json`. Project paths always resolve from the repository root. As an alternative, merge the following association into your workspace's `.vscode/settings.json`. Target just your product policies, since unrelated YAML files may use other formats.

```json
{
  "yaml.schemas": {
    "./architecture.schema.json": ["architecture.yaml", "ci/core.yaml"]
  }
}
```

Commit the exported file with the association and regenerate it on CLI upgrades. Neither `init` nor `validate` edits editor settings.

| Command | What it verifies | Exit codes |
|---|---|---|
| `schema` | Exports the installed Draft 7 schema to stdout. No policy is required. | 0 on success |
| `validate` | Uses the same policy reader as `check`, including YAML syntax, required keys, duplicate entries, project existence, self-references and symlinks. No restore, MSBuild evaluation or compilation. | 0 valid, 2 invalid or unreadable |
| `check` | Evaluates the solution graph or builds the selected Core and evaluates rules. | 0 pass, 1 block, 2 incomplete, 3 review |

The editor checks structure. Only the CLI can check the actual files and enforce source-level rules such as unquoted `version: 1`, prohibited aliases and the 64 KiB limit. Quote a path or generator name that starts with a digit, for example `project: "3rdParty.Core/3rdParty.Core.csproj"`. The editor accepts it without quotes, but the CLI reports SPEC004. A valid policy does not guarantee a valid project, analyzer installation or rule compliance. Keep `check` in CI. Both commands accept `--policy` and `--format text|json|sarif`. Validation reports use `operation: validate` and an empty `covered` list.

### Reproduce the editor checks

With Node.js 24 and the feed built above, run the same comparison as CI. The tests install the YAML language service and JSON Schema validator locally. The CLI itself needs neither Node.js nor a network connection for validation.

```bash
npm ci --prefix tests/product/policy --ignore-scripts --no-audit --no-fund
dotnet tool install CH.Architecture --tool-path ../policy-tools --version 0.1.0-ci.123.1 --source ../ch-feed
node tests/product/policy/verify.mjs ../policy-tools/ch-arch
```

## Policy selection

Run `ch-arch check` in the repository root to use `architecture.yaml`. To select a complete policy for CI, run `ch-arch check --policy ci/core.yaml --format json`. Options can appear in either order. Paths in both policies start at the repository root. A selected file replaces the default for that invocation. The CLI does not merge policies or write changes during a check. Choose the policy explicitly in trusted CI configuration.

```yaml
version: 1
profile: fcis-core
project: src/Shop.Core/Shop.Core.csproj
unresolved: review
dependencies:
  allowProjects:
    - src/Contracts/Contracts.csproj
```

- Omit `dependencies` for the original purity coverage. Set `allowProjects: []` to forbid all project references. A nonempty list permits existing projects by exact, case-sensitive path. Entries are optional dependencies, so an unused permission creates no finding.
- The CLI reads evaluated `ProjectReference` items from the same Release build as purity. An unlisted target produces AR004 even when unused. The location is the selected project because a reference may originate in an import. Only direct references count. If Core references Contracts and Contracts references Shared, Shared does not need an entry, even though the SDK makes its types available to Core. Direct assembly references (`<Reference>` with a `HintPath`), package dependencies, observed type usage and solution traversal are outside its scope, so a DLL reference to an unlisted project passes.
- Text, JSON and SARIF share the same diagnostics and exit code. JSON and SARIF identify an explicitly selected policy and include AR004 in `covered` when checked. A forbidden reference and FC012U yield both findings and exit 1. Incomplete evidence yields exit 2 with no claimed coverage.
- Use repository-relative `.yaml` or `.yml` files and forward slashes. Parent traversal and symlinks are rejected. A missing or invalid selection fails the check. FCIS `init` and ordinary builds still use `architecture.yaml`. Both `check` and `validate` accept an alternate policy. If it selects a different project, add the analyzer reference to that project by hand. AR006 prints the exact element.

## Solution dependencies

Run in a trusted checkout with .NET SDK 10 or 11. Restore your dependencies first so MSBuild can see generated imports. Use a separate policy if you already have a Core check.

```bash
ch-arch init --template solution --solution Shop.slnx --policy solution.yaml
# Edit the permitted direct targets, then run both commands.
ch-arch validate --policy solution.yaml
ch-arch check --policy solution.yaml --format sarif > dependencies.sarif
```

Every member of the `.sln` or `.slnx` must be a C# project. One member of another type, such as `docker-compose.dcproj` or an `.fsproj`, stops `init`, `validate` and `check` with SPEC004, because skipping it would leave a gap in the graph. Use a separate solution file with only the C# projects in that case. `init` lists every member with an empty allowlist and needs the policy's folder to exist. Existing references earn no automatic permission. It preserves an existing policy for that solution and refuses a different scope. Omit `--policy` to use `architecture.yaml`. No analyzer installation or project edits are required for this profile.

```yaml
version: 1
profile: solution
solution: Shop.slnx
projects:
  - project: Domain/Core.csproj
    allowProjects: []
  - project: IO/Store.csproj
    allowProjects: [Domain/Core.csproj]
  - project: Web/Api.csproj
    allowProjects: [IO/Store.csproj]
```

Use exact case-sensitive paths relative to the repository root, including when the solution is in a subdirectory. List every member once. Allowed targets must belong to the solution. Adding or removing a project requires updating the policy. Validation reads membership with Microsoft.VisualStudio.SolutionPersistence and runs no MSBuild processes.

`check` evaluates each single-target C# project with `Configuration=Release` and `SolutionDir`. It reads direct `ProjectReference` items from MSBuild evaluation, including imported and unused references. It runs no restore, build or compiler targets. References added by running targets, solution build-order entries, per-project solution configuration mappings, package/DLL references and type usage are outside this check. Keep `fcis-core` as a separate check for purity.

- AR004 blocks a direct edge outside the source project's allowlist, including edges leaving the solution. An indirect dependency needs no entry.
- AR002 blocks a cycle even when every edge is permitted. Projects that can reach each other form one group. The report shows one example path per group. Breaking that path can reveal another one in the same group.
- A complete scan includes the observed adjacency list in JSON `projects` and SARIF `runs[0].properties.projects`. A violation returns 1. Unsupported members, missing policies and incomplete evaluation return 2 with empty coverage. Multi-target projects require per-framework evaluation and currently fail the scan.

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

The default is `architecture.baseline.json`. A custom path must be a repository-relative `.json` file with existing parents and no symlinks. Write operations use a temporary file in the same directory. The file uses LF and unescaped Unicode on every operating system. An invalid baseline, mismatched policy path, project, solution or rule coverage, incomplete scan or summarized report returns 2 and leaves the snapshot alone. Use separate files for different scopes. If the scope of one policy changes, for example after adding `dependencies.allowProjects`, review the full check, delete its baseline and run `create` again.

A baseline needs every finding listed individually. Its scan and file may each use 64 MiB, compared with 16 MiB for `check`, because each finding also carries its member and digest. A finding in a linked source file outside the repository root returns 2, since its path depends on the checkout.

Use `--format text` (default) or `--format json`. A completed comparison returns `ch.architecture.baseline.result/1` with `scanStatus`, command `exit`, `written`, totals and per-key counts for existing, added and resolved occurrences. Creation compares against an empty set. Errors use the usual `ch.architecture/1` check-failed report. A successful write can record a blocking scan. **The baseline never changes the exit code or diagnostics of `ch-arch check`.**

### How matching works

The versioned `ch.architecture.baseline/1` file stores sorted keys and positive counts. A source key includes the rule, severity, physical repository-relative file, containing member and a SHA-256 digest of the file, analyzer reason and detail. Line numbers, columns, compiler display mappings and timestamps do not enter the key. Nor do whitespace, line endings and comments inside the target of a write. Moving a finding to another member or file, changing its operation detail or renaming its owner can produce a removal and addition. Identical operations inside one member share a count. For example, adding a second clock read leaves one existing and one added. Replacing one identical occurrence with another inside that member is indistinguishable.

Dependency findings use the source and target project paths. For cycles, a baseline records every reference between two projects of the same group, instead of the one example path in `check`. A new cycle therefore always adds a finding, even beside or inside an existing one, and removing a reference never does. Unmatched entity names include the reason. Each unaccepted generator is one review item with a digest of its operations. Accepted generators stay outside the finding set.

Review policy edits alongside changes to the baseline. Changing the rules in place can change which findings appear. Local comparison uses the file in the working tree. For pull request checks, use the committed comparison below.

## Pull request gate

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

The solution profile restores packages in each snapshot before evaluating it, because packages can add project references. A failed restore returns 2. The exception is a project cycle, which NuGet cannot restore: a new cycle still returns 1.

Each commit is scanned with its own copy of the selected policy. If the bytes differ, including comments and line endings, the result contains a `GATE003` warning and is at least `review`. This lets one commit add a project together with its policy entry. A looser policy can hide additions and a stricter one can report existing code as added, so review the policy diff. A policy missing from either commit returns 2. Use `check` in the pull request that introduces it.

A finding counts as moved, and not as added, when the same rule and operation disappears elsewhere and either the file or the containing member is unchanged. This covers renaming a file, or changing the name or signature of a method. Changing both at once gives an addition. Replacing a violation with an identical one in the same file also counts as moved. `baseline diff` does not pair moved findings.

| Exit | Status | Meaning |
|---|---|---|
| 0 | `pass` | No added occurrences and the same policy, even if old findings remain. |
| 1 | `block` | Added errors or new warnings covered by `unresolved: block`. |
| 2 | `check-failed` | Invalid Git input, missing policy, different profile, failed restore or incomplete scan. |
| 3 | `review` | Only new warnings requiring review, or a changed policy without new errors. |

Text, JSON and SARIF show only additions, and `GATE003` if it applies, after a complete comparison. JSON uses `operation: gate` and a `gate` object with `base` (the scanned merge base), `requestedBase`, `head`, `baseStatus`, `headStatus`, `total` (existing, added, resolved), `moved` and `policyChanged`. Moved findings are outside the totals. SARIF stores that object under `runs[0].properties.gate`. For example, an old error and one new review warning give a head scan of `block` and a gate verdict of `review`. An incomplete comparison returns diagnostics and empty coverage. Use `check` for a full report. The [baseline identity rules](#how-matching-works) apply, including duplicate counts and individual edges in cycles. Locations for identical occurrences are examples, since their exact correspondence is unknowable.

Use a trusted tool installation and a disposable build environment without credentials for executing project code. MSBuild runs for both revisions. Temporary directories separate inputs but provide no process isolation. Allow space for both trees and build outputs. Both commits must work with the installed tool and matching analyzer version. Gate requires ordinary tracked files with UTF-8 paths. Symlinks, submodules, paths with control characters, backslashes or colons, and builds that depend on Git metadata or checkout filters are unsupported. Make package feeds and SDKs available from the temporary builds. `GATE001` identifies a Git input problem and includes Git's own error. `GATE002` identifies a missing policy or a scope mismatch. `GATE003` reports a changed policy.

## Consumer CI

Start with the [reusable templates](#reusable-consumer-templates) for GitHub Actions and Azure DevOps Services. The following feed setup also supports local development and custom builds.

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

### Reusable consumer templates

The [GitHub reusable workflow](../.github/workflows/ch-architecture.yml) and [Azure Pipelines job template](../ci/azure-pipelines.yml) install a matched CLI and analyzer from a trusted **CH-Architecture-product** artifact. They work before the first package publication. Both templates are self-contained on hosted Ubuntu. The caller needs a committed policy and a buildable checkout. For Core checks, pin the same analyzer version in the project. Solution checks use the CLI alone.

1. Pick a successful product workflow run on a reviewed `main` commit. Record its numeric run ID and the **Consumer manifest SHA-256** shown in the pack job summary. For an earlier artifact, run `sha256sum manifest.json` on a trusted extracted copy. Use the file hash, not the ZIP digest.
2. Store the run ID and lowercase digest as trusted CI variables. Keep the pin independent of the download. Set the secret `CH_PRODUCT_TOKEN` to a token with Actions read access to the product repository for cross-repository downloads. Only the download step receives it. Never pass a privileged token to builds of untrusted PRs.
3. Copy the chosen YAML file to the same path in the consumer repo, or reference a reviewed revision as described below. Configure a required job and retain the report artifact. For the first PR introducing a policy, set `mode: check`. Switch to `auto` once the policy exists on the target branch.

| GitHub input | Azure parameter | Default and effect |
|---|---|---|
| `product-run` | `productRun` | Required. Numeric GitHub run ID or `current` for an upstream artifact. |
| `manifest-sha256` | `manifestSha256` | Required. Verifies the manifest before checking both package hashes and installing the CLI. |
| `policy` | `policy` | `architecture.yaml`. Set `solution.yaml` for a separate solution policy. |
| `mode` | `mode` | `auto` uses `gate` for PRs and the GitHub merge queue. Branch builds use `check`, or `baseline` when that input is set. Set `check`, `gate` or `baseline` to force one. |
| `baseline` | `baseline` | Empty. Path of a committed [baseline](#finding-baselines). Branch builds then run `baseline diff` and fail only for additions. |
| `allow-review` | `allowReview` | `false`. With `true`, exit 3 passes with a warning. See [results that need a review](#results-that-need-a-review). |
| `format` | `format` | `json` or `sarif`. A single scan produces the selected report. |
| `dotnet-version` | `dotnetVersion` | `10.0.x`. Choose an SDK compatible with the consumer. |
| `artifact-name` | `artifactName` | `architecture-report`. Give every invocation in one run a distinct name. |
| secret `nuget-credentials` | `setupSteps` | Optional access to [private NuGet feeds](#private-nuget-feeds). |

The scan step preserves the [CLI verdict](#pull-request-gate). A block (1), incomplete scan (2) or, by default, a review (3) fails the job. The log lists up to 20 findings, errors first, and GitHub also shows them in the job summary. The artifact keeps `exit-code.txt`, `manifest.json` and the full `architecture.json` or `architecture.sarif` even on failure. A baseline comparison is always JSON. Setup, a failed solution restore or missing PR metadata can fail before a report exists. Incomplete PR metadata never falls back to a full check. SARIF stays in the artifact. No repository write permissions are needed.

Both templates download the official artifact using GitHub CLI, verify it and populate an isolated NuGet cache before checking out the consumer without persisted credentials. Use a disposable runner. The scan executes project code and requires access to the project's other dependencies. Review CI definition changes independently. For a solution policy, `check` and `baseline` first restore the solution, because MSBuild silently skips references added by packages that are not restored. A failed restore returns 2, unless the scan finds a project cycle, which NuGet cannot restore. `gate` restores both of its snapshots itself.

Where PRs cannot receive secrets, supply the verified pair from an upstream job in the same pipeline with `product-run: current` or `productRun: current`. Publish the three files at the root of an artifact named `CH-Architecture-product`, keep the trusted digest, omit the product token and declare the producer in GitHub `needs` or Azure `dependsOn`. Mirror an approved artifact before its retention period expires.

#### Projects with existing findings

Run `check` locally, review the findings and commit a [baseline](#finding-baselines). Set `baseline: architecture.baseline.json` in the template call. PRs and the merge queue still use `gate`, which ignores the baseline. Builds of `main` then fail only when something was added since the baseline.

#### Results that need a review

`gate` returns 3 when a PR changes the policy or adds a warning. A required job then blocks the merge even after someone has reviewed the change. Set `allow-review: true` on GitHub or `allowReview: true` on Azure to pass with a warning instead. `exit-code.txt` still records 3. The template cannot tell whether anyone looked, so first require an approval for the policy files, with [CODEOWNERS](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/customizing-your-repository/about-code-owners) on GitHub or [required reviewers](https://learn.microsoft.com/en-us/azure/devops/repos/git/branch-policies#automatically-include-code-reviewers) on Azure Repos. The option covers every result with exit 3, including `FC012U` findings under `unresolved: review`.

#### Private NuGet feeds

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

### GitHub Actions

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

### Azure DevOps Services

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

### Test the templates

From the product root, install PyYAML 6.0.3 and run `python3 tests/product/ci_templates.py ../ch-feed` against a packed pair. The test runs the Bash from both YAML files against local Git histories and a local NuGet feed that requires a login. The product workflow also calls the GitHub reusable workflow on a small solution containing the product projects. Azure service orchestration requires an Azure DevOps pipeline.

## Generated code

Source generators write code that nobody in the application can fix. Their findings use FC012G, appear once per generator and leave a native build alone. The first check returns `review` with the generator name, the number of findings and the first location. After reviewing a generator, accept it by assembly name in `architecture.yaml`.

```yaml
acceptedGenerators: [System.Text.RegularExpressions.Generator]
```

An accepted generator no longer affects the result, but its counts stay in every report format. Other generators still need review, or are blocked under `unresolved: block`. Only output that the compiler places in the generator directory qualifies. An `<auto-generated>` header changes nothing. Placing a compiled file in that directory by hand or turning FC012G off returns `check-failed` with AR006.

## Release procedure

1. Set `VersionPrefix` in [Directory.Build.props](../src/product/Directory.Build.props) through review. Local builds default to `0.1.0-preview.0` at the current prefix. CI uses `0.1.0-ci.RUN_ID.ATTEMPT`.
2. After merge, select an approved main commit and a fresh tag matching the prefix, either `v0.1.0-preview.N` with a positive integer N or `v0.1.0`. Dry-run the tag locally with `python3 eng/release.py pack ../tag-feed --tag v0.1.0-preview.1`. This creates no tag.
3. After approval, create the tag and manually dispatch **CH-Architecture product** on that tag. Leave `publish` off for verification only. The workflow checks main ancestry. A tag push alone does not publish.
4. For an authorized release, dispatch with `publish` enabled on the tag. Only the publish job gets package write access. It verifies the commit, tag, assets and checksums of the pair tested in that run and pushes the analyzer first, then the CLI to GitHub Packages under the repository owner.
5. Confirm both versions are available and retain the manifest. After the first publication, check the visibility and access of each package, because [GitHub makes new packages private by default](https://docs.github.com/en/packages/learn-github-packages/configuring-a-packages-access-control-and-visibility). If only one upload succeeds, stop distribution, investigate and issue a fresh matching pair under a new version. Never silently skip duplicates or mix versions.

No public NuGet.org publishing is configured.

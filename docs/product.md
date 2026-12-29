# Building and releasing CH.Architecture

[Roadmap](../ROADMAP.md#product-development) · [Install and try the CLI in Thai](getting-started.th.md) · [Product workflow](../.github/workflows/product.yml)

[Internal Preview 2](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) published both packages as `0.1.0-preview.2`. See [installation](getting-started.md), [changes since Preview 1](../CHANGELOG.md) and the [pilot criteria](../ROADMAP.md#dev-18-pilot).

This guide is for maintainers building the package pair. For applications, see [policy selection](policy-reference.md), [finding baselines](baseline.md) and [consumer CI](ci-cd.md). MSBuild can execute project code. Run checks only in an appropriate build environment.

| Source | Responsibility |
|---|---|
| [VS Code](../src/product/vscode/) | Invoke the installed tool in trusted folders and convert CLI JSON to editor diagnostics. |
| [Core](../src/product/Core/) | Compare finding counts, find project cycles, match allowed project paths and decide pass, review, block or check failure from supplied evidence. No filesystem, process or network access. |
| [Cli](../src/product/Cli/) | Initialize the project, read YAML, invoke the compiler and render text, JSON, SARIF, HTML or bounded agent output where supported. Ships the Core assembly inside the `CH.Architecture` tool. |
| [Discovery](../src/product/Discovery/) | Collect source and symbol evidence for [discover](discovery.md) and [adopt](adoption.md). The tool carries the compiler extension and its MSBuild target. |
| [Purity](../src/product/Purity/) | Package the [shared analyzer sources](../src/CH.Purity/) and MSBuild targets as `CH.Architecture.Purity`. The analyzer also checks the product Core. |

The POC directories retain their own experiments and evidence. Changes to promoted behavior need product tests. The build copies only the product and shared analyzer sources into a temporary directory.

## Build and test

Use a clean Git checkout on Linux, Python 3.12, .NET SDK 10.0.1xx and 11.0.101 in one installation, and access to NuGet for locked restore. Run from the repository root. Pick an empty output directory and a fresh build number for each package pair.

```bash
python3 eng/release.py pack ../ch-feed --build 123.1
python3 eng/release.py verify ../ch-feed --build 123.1
python3 tests/product/test_release.py ../ch-feed
```

The script builds the purity and discovery analyzers with SDK 10, then the CLI and Core with SDK 11 for C# 15. Both packages target .NET 10. A disposable Core build must reject an injected clock read with FC012. The feed contains two `.nupkg` files and a `manifest.json` with version, Git HEAD, SDK versions and SHA-256 checksums. The hashes detect changes relative to the manifest. Obtain the entire artifact from a trusted run.

Run each consumer test with its indicated SDK available in isolation. CI uses separate jobs and downloads the same **CH-Architecture-product** artifact into both. The CORE05 replay covers suppressed findings, disabled or removed analyzers, generated code and malformed policies. POC-14B covers entity mutation profiles and POC-14D covers Central Package Management. All three install the product packages from the feed.

```bash
# SDK 11
python3 tests/product/consumer.py ../ch-feed 11
python3 tests/product/policy_exceptions.py ../ch-feed 11
python3 tests/product/solution.py ../ch-feed 11
python3 tests/product/baseline.py ../ch-feed 11
python3 tests/product/gate.py ../ch-feed 11
python3 research/core/poc-core05/verify.py --feed ../ch-feed
python3 research/fcis/poc-14b/compare.py --feed ../ch-feed
# SDK 10 only
python3 tests/product/consumer.py ../ch-feed 10
python3 tests/product/policy_exceptions.py ../ch-feed 10
python3 tests/product/solution.py ../ch-feed 10
python3 tests/product/baseline.py ../ch-feed 10
python3 tests/product/gate.py ../ch-feed 10
python3 research/fcis/poc-14d/verify.py --feed ../ch-feed
```

## Agent regression

Run `python3 tests/product/agent.py ../ch-feed` from the repository root. The release tests also run these fixtures. They install the tool, exercise a disposable consumer and Git history, then verify repair limits with local processes. They do not contact an AI provider. See [agent hooks](agents.md).

## Product self-hosting

For Product changes, CI checks our own code with the installed packages. The [solution policy](../tests/product/ci/solution.yaml) allows only CLI → Core across the four Product projects. The [Core policy](../tests/product/ci/core.yaml) blocks restricted effects and unresolved calls. CLI and analyzer implementation code are outside the purity scope.

Run from a clean checkout with the feed built above. The runner verifies the manifest against HEAD and scans committed files in a disposable clone. It imports [SelfCheck.targets](../eng/SelfCheck.targets) only in that environment to replace Core's build-time analyzer DLL with the exact packaged analyzer. It leaves the original project and lock files untouched.

```bash
python3 eng/self_check.py --feed ../ch-feed --reports ../ch-reports
python3 tests/product/test_self_check.py ../ch-reports
```

- **self-check** runs on the candidate build, including the proposed merge on PRs. It checks the evaluated graph, Core source inclusion, rule coverage and both zero-finding baselines. It then injects a clock read and an unresolved call in a temporary commit, followed by a forbidden reference that creates a cycle. Missing FC012, FC012U, AR004 or AR002 fails the job. The positive scans must pass, the negative probes must block and a comment added to the Core policy must ask for a review. Core restores only from the Product feed, so adding a NuGet package to it fails by design.
- **self-gate** builds an independent CLI and analyzer from the target SHA for PRs and merge groups. It runs the target branch runner against the merge base and proposed head. New findings, incomplete comparisons and a project missing from the solution fail CI. When nothing else was found, a changed policy or baseline passes with a **Review needed** warning, because an intended architecture change needs a person, not a red job. Moving the Core project or removing a rule from its policy still fails, because the target branch runner expects both.
- The log lists up to 20 findings for each scan. If the target branch has no Core policy yet, the comparison uses the proposed runner with target packages, a full Core check and baseline diff, and the existing solution gate. A branch that started before the policy existed must first merge the target branch.
- Download **product-self-check** and **product-self-gate** in Actions. The runner requests JSON, SARIF and [offline HTML](cli-reference.md#html-reports) separately for each real scan. The gate uses the formats supported by its target branch runner. Baseline diffs and negative probes use JSON. See `comparison.json` for the build commit, scanned commit and, for comparisons, merge base and changed inputs. A setup failure can prevent report creation.

To replay a PR locally, pack a separate feed in a checkout of the target SHA. From the proposed checkout with full history, run the target checkout's `eng/self_check.py` with that feed, a fresh reports directory and `--base <target-sha> --head <proposal-sha>` using full commit IDs. Review changes to the workflow, runner, policies, baselines and build files. MSBuild can execute proposed code. These jobs provide evidence for review and run with read-only repository permissions. Merge requirements are configured separately in repository rules. The workflow runs only for PRs that touch its trigger paths, so do not make its jobs required checks without removing that filter. Other PRs would wait for them forever.

The self-check job also opens the disposable solution probe in Chrome with networking disabled. To repeat it after the local checks above, install Chrome and `playwright==1.55.0` for Python, then run `python3 tests/product/report_browser.py ../ch-reports`. The CLI itself requires neither Playwright nor an installed browser.

## Reproduce the team dashboard

With the same packaged feed, self-check reports, Chrome and Playwright, run `python3 tests/product/dashboard.py ../ch-feed ../ch-reports`. This installs the tool in a temporary directory, feeds it the two Product checks and three disposable probes, and tests offline filtering and JSON export. CI includes `dashboard-demo.html` in **product-self-check**. Its demo repositories deliberately block or request review. The Product results are separate. See [input format and exit codes](dashboard.md).

## Reproduce the editor checks

With Node.js 24 and the feed built above, run the same comparison as CI. The tests install the YAML language service and JSON Schema validator locally. The CLI itself needs neither Node.js nor a network connection for validation.

```bash
npm ci --prefix tests/product/policy --ignore-scripts --no-audit --no-fund
dotnet tool install CH.Architecture --tool-path ../policy-tools --version 0.1.0-ci.123.1 --source ../ch-feed
node tests/product/policy/verify.mjs ../policy-tools/ch-arch
```

### Package and test the VS Code extension

Use the same feed on Linux with Node.js 24, unzip, Xvfb and the desktop libraries required by VS Code. The last step downloads VS Code and runs the extracted extension in a disposable project with a local tool manifest. Set `VSCODE_EXECUTABLE_PATH` to use an existing executable or omit `xvfb-run -a` and `--host` for the CLI integration test alone.

```bash
npm ci --prefix tests/product/vscode --ignore-scripts --no-audit --no-fund
node --test tests/product/vscode/cli.test.js
out=$(mktemp -d)
bash tests/product/vscode/package.sh "$out"
unzip -q "$out/ch-architecture.vsix" -d "$out"
xvfb-run -a node tests/product/vscode/run.js ../ch-feed "$out/extension" --host
```

The product workflow uploads the tested VSIX as **CH-Architecture-vscode**. The preview has a separate extension version. Use the CLI and analyzer from the same workflow run. No step publishes to the VS Code Marketplace.

## Test the CI templates

From the product root, install PyYAML 6.0.3 and run `python3 tests/product/ci_templates.py ../ch-feed` against a packed pair. The test runs the Bash from both YAML files against local Git histories and a local NuGet feed that requires a login. The product workflow also calls the GitHub reusable workflow on a small solution containing the product projects. Azure service orchestration requires an Azure DevOps pipeline.

## Release procedure

1. Set `VersionPrefix` in [Directory.Build.props](../src/product/Directory.Build.props) through review. Local builds default to `0.1.0-preview.0` at the current prefix. CI uses `0.1.0-ci.RUN_ID.ATTEMPT`.
2. After merge, select an approved main commit and a fresh tag matching the prefix, either `v0.1.0-preview.N` with a positive integer N or `v0.1.0`. Dry-run the tag locally with `python3 eng/release.py pack ../tag-feed --tag "$NEW_TAG"`, where `NEW_TAG` is the proposed fresh tag. This creates no tag.
3. After approval, create the tag and manually dispatch **CH-Architecture product** on that tag. Leave `publish` off for verification only. The workflow checks main ancestry. A tag push alone does not publish.
4. For an authorized release, dispatch with `publish` enabled on the tag. Only the publish job gets package write access. It verifies the commit, tag, assets and checksums of the pair tested in that run and pushes the analyzer first, then the CLI to GitHub Packages under the repository owner.
5. Confirm both versions are available and retain the manifest. After the first publication, check the visibility and access of each package, because [GitHub makes new packages private by default](https://docs.github.com/en/packages/learn-github-packages/configuring-a-packages-access-control-and-visibility). If only one upload succeeds, stop distribution, investigate and issue a fresh matching pair under a new version. Never silently skip duplicates or mix versions.

No public NuGet.org publishing is configured.

## Consumer documentation

Start with the [English quick start](getting-started.md) or [คู่มือภาษาไทย](getting-started.th.md). For an existing domain, see [evidence and policy decisions](ddd-guide.md) and the [Preview 2 example](examples.md). These links also support readers of earlier package guides.

- <a id="editor-and-validation"></a>[Editor and validation](policy-reference.md#editor-and-validation)
- <a id="policy-selection"></a>[Policy selection](policy-reference.md#policy-selection)
- <a id="solution-dependencies"></a>[Solution dependencies](policy-reference.md#solution-dependencies)
- <a id="finding-baselines"></a>[Finding baselines](baseline.md#finding-baselines)
- <a id="how-matching-works"></a>[How matching works](baseline.md#how-matching-works)
- <a id="pull-request-gate"></a>[Pull request gate](ci-cd.md#pull-request-gate)
- <a id="consumer-ci"></a>[Consumer CI and NuGet sources](ci-cd.md#consumer-ci)
- <a id="github-packages-access"></a>[GitHub Packages access](ci-cd.md#github-packages-access)
- <a id="install-and-initialize"></a>[Install and initialize](ci-cd.md#install-and-initialize)
- <a id="github-actions"></a>[GitHub Actions](ci-cd.md#github-actions)
- <a id="reusable-consumer-templates"></a>[Reusable CI templates](ci-cd.md#reusable-consumer-templates)
- <a id="generated-code"></a>[Generated code](diagnostics.md#generated-code)

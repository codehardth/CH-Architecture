# Building and releasing CH.Architecture

[Roadmap](../ROADMAP.md#product-development) · [Install and try the CLI in Thai](getting-started.th.md) · [Product workflow](../.github/workflows/product.yml)

This guide is for maintainers building the package pair. For applications, see [policy selection](policy-reference.md), [finding baselines](baseline.md) and [consumer CI](ci-cd.md). MSBuild can execute project code. Run checks only in an appropriate build environment.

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

## Reproduce the editor checks

With Node.js 24 and the feed built above, run the same comparison as CI. The tests install the YAML language service and JSON Schema validator locally. The CLI itself needs neither Node.js nor a network connection for validation.

```bash
npm ci --prefix tests/product/policy --ignore-scripts --no-audit --no-fund
dotnet tool install CH.Architecture --tool-path ../policy-tools --version 0.1.0-ci.123.1 --source ../ch-feed
node tests/product/policy/verify.mjs ../policy-tools/ch-arch
```

## Test the CI templates

From the product root, install PyYAML 6.0.3 and run `python3 tests/product/ci_templates.py ../ch-feed` against a packed pair. The test runs the Bash from both YAML files against local Git histories and a local NuGet feed that requires a login. The product workflow also calls the GitHub reusable workflow on a small solution containing the product projects. Azure service orchestration requires an Azure DevOps pipeline.

## Release procedure

1. Set `VersionPrefix` in [Directory.Build.props](../src/product/Directory.Build.props) through review. Local builds default to `0.1.0-preview.0` at the current prefix. CI uses `0.1.0-ci.RUN_ID.ATTEMPT`.
2. After merge, select an approved main commit and a fresh tag matching the prefix, either `v0.1.0-preview.N` with a positive integer N or `v0.1.0`. Dry-run the tag locally with `python3 eng/release.py pack ../tag-feed --tag v0.1.0-preview.1`. This creates no tag.
3. After approval, create the tag and manually dispatch **CH-Architecture product** on that tag. Leave `publish` off for verification only. The workflow checks main ancestry. A tag push alone does not publish.
4. For an authorized release, dispatch with `publish` enabled on the tag. Only the publish job gets package write access. It verifies the commit, tag, assets and checksums of the pair tested in that run and pushes the analyzer first, then the CLI to GitHub Packages under the repository owner.
5. Confirm both versions are available and retain the manifest. After the first publication, check the visibility and access of each package, because [GitHub makes new packages private by default](https://docs.github.com/en/packages/learn-github-packages/configuring-a-packages-access-control-and-visibility). If only one upload succeeds, stop distribution, investigate and issue a fresh matching pair under a new version. Never silently skip duplicates or mix versions.

No public NuGet.org publishing is configured.

## Consumer documentation

These links also support readers of earlier package guides.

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

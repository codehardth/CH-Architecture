# Building and releasing CH.Architecture

[Roadmap](../README.md#product-development) · [Install and try the CLI in Thai](getting-started.th.md) · [Product workflow](../.github/workflows/product.yml)

The first product slice checks a single trusted C# Core project. MSBuild can execute project code. Run checks only in an appropriate build environment.

| Source | Responsibility |
|---|---|
| [Core](../src/product/Core/) | Decide pass, review, block or check failure from supplied evidence. No filesystem, process or network access. |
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

Run each consumer test with its indicated SDK available in isolation. CI uses separate jobs and downloads the same **CH-Architecture-product** artifact into both. The last command replays the existing Central Package Management fixtures against the product packages.

```bash
# SDK 11
python3 tests/product/consumer.py ../ch-feed 11
# SDK 10 only
python3 tests/product/consumer.py ../ch-feed 10
python3 poc-14d/verify.py --feed ../ch-feed
```

## Consumer CI

Use a successful main build or approved release. Configure the same trusted NuGet feed for tool installation and project restore. Set `version` to the exact version in the manifest. For a local artifact, use its extracted folder as a NuGet source on each runner. Keep access credentials out of version control.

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

Exit codes are 0 for pass, 1 for block, 2 for an incomplete check and 3 for review. A version mismatch requires repairing the tool and analyzer pair before relying on the result.

## Release procedure

1. Set `VersionPrefix` in [Directory.Build.props](../src/product/Directory.Build.props) through review. Local builds default to `0.1.0-preview.0` at the current prefix. CI uses `0.1.0-ci.RUN_ID.ATTEMPT`.
2. After merge, select an approved main commit and a fresh tag matching the prefix, either `v0.1.0-preview.N` with a positive integer N or `v0.1.0`. Dry-run the tag locally with `python3 eng/release.py pack ../tag-feed --tag v0.1.0-preview.1`. This creates no tag.
3. After approval, create the tag and manually dispatch **CH-Architecture product** on that tag. Leave `publish` off for verification only. The workflow checks main ancestry. A tag push alone does not publish.
4. For an authorized release, dispatch with `publish` enabled on the tag. Only the publish job gets package write access. It verifies the commit, tag, assets and checksums of the pair tested in that run and pushes the analyzer first, then the CLI to GitHub Packages under the repository owner.
5. Confirm both versions are available and retain the manifest. If only one upload succeeds, stop distribution, investigate and issue a fresh matching pair under a new version. Never silently skip duplicates or mix versions.

No public NuGet.org publishing is configured.

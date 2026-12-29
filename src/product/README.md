# CH.Architecture

Install the CLI and restore the private analyzer from the same feed at the same exact version.
Run in a trusted repository with the .NET 10 or 11 SDK. Choose a Core purity check or a solution dependency check in Release.

For an existing project, [preview the first scan and baseline](https://github.com/codehardth/CH-Architecture/blob/main/docs/adoption.md) with `ch-arch adopt --project Shop.Domain.csproj --format html > adoption.html` before initialization.

Run `ch-arch discover --project Shop.Domain.csproj --format html > discovery.html` to inspect entity candidates. On a configured project, [compare a proposed selection](https://github.com/codehardth/CH-Architecture/blob/main/docs/examples.md) with `adopt --entity` before approving it. A discovery result grants no exception.

Configure the trusted source. GitHub Packages needs a token with `read:packages`, even for public packages. See [feed setup](https://github.com/codehardth/CH-Architecture/blob/main/docs/ci-cd.md#consumer-ci).
Set `version` to the version on the package page, or to the one in `manifest.json` for a downloaded workflow artifact. Run `dotnet new tool-manifest` once if the repository has no tool manifest.

```bash
dotnet tool install CH.Architecture --local --version "$version"
dotnet tool run ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
dotnet tool run ch-arch validate
dotnet tool run ch-arch check --format json
```

For VS Code with YAML by Red Hat, run `dotnet tool run ch-arch schema > architecture.schema.json`
and put `# yaml-language-server: $schema=./architecture.schema.json` at the top of `architecture.yaml`.
Refresh the local schema when upgrading the tool. `validate` checks the policy and referenced paths without a build.
Run `check` to enforce architecture rules.
Save a searchable offline report with `dotnet tool run ch-arch check --format html > architecture.html`.
Open it in a browser and select **Download JSON** to get the same results without a second scan.

The default strict policy blocks forbidden operations (FC012) and requests review for unresolved calls (FC012U).
Use `ch-arch check --policy ci/core.yaml` to select another complete policy from the repository root.
Add `dependencies: {allowProjects: []}` to forbid all direct project references (AR004), or list the exact project paths to allow.
Exit codes are 0 for pass, 1 for block, 2 for an incomplete check and 3 for review.
Keep the analyzer feed available during restore. Commit the tool manifest, analyzer package reference and architecture.yaml.

[Build and release guide](https://github.com/codehardth/CH-Architecture/blob/main/docs/product.md)

[CLI commands](https://github.com/codehardth/CH-Architecture/blob/main/docs/cli-reference.md) · [Policy examples](https://github.com/codehardth/CH-Architecture/blob/main/docs/policy-reference.md) · [Troubleshooting](https://github.com/codehardth/CH-Architecture/blob/main/docs/diagnostics.md)

## Solution dependencies

```bash
dotnet tool run ch-arch init --template solution --solution Shop.slnx --policy solution.yaml
# Review allowProjects for every project. Each list starts empty.
dotnet tool run ch-arch validate --policy solution.yaml
dotnet tool run ch-arch check --policy solution.yaml
```

Use a `.sln` or `.slnx` that contains only single-target C# projects. The solution profile checks evaluated direct project references (AR004) and cycles (AR002). Keep the Core check for purity.

## Track existing findings

Review the full check, then run `dotnet tool run ch-arch baseline create` once and commit `architecture.baseline.json`.
Use `baseline diff` to inspect changes and `baseline update` to remove resolved findings. Additions require explicit `update --accept-new`.
The regular check continues to report every finding. Use a separate `--baseline` file for each `--policy`.

## Compare two commits

Run `dotnet tool run ch-arch gate --base "$BASE_SHA" --head "$HEAD_SHA"` at the Git root with the full history available locally.
The tool rescans the head and its merge base with `--base`, and reports added occurrences only. Omitting `--head` uses committed HEAD.
The usual check exit codes apply to the additions. A changed policy triggers review (3) unless new violations block (1) or the scan fails (2).
See [PR gate setup and limitations](https://github.com/codehardth/CH-Architecture/blob/main/docs/ci-cd.md#pull-request-gate).

## Coding agents

Use `dotnet tool run ch-arch baseline diff --format llm --include-warnings` with a reviewed snapshot. With `gate --guardrails`, a protected file change or a possible suppression can return 3 with zero added findings. See [agent checks and exit handling](https://github.com/codehardth/CH-Architecture/blob/main/docs/agents.md).

## Consumer CI

Use the [GitHub Actions and Azure DevOps templates](https://github.com/codehardth/CH-Architecture/blob/main/docs/ci-cd.md#reusable-consumer-templates) to pin a tested package pair, compare PRs and retain a JSON or SARIF report on failure.

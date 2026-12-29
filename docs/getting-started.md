# Try CH-Architecture in a C# repository

[ภาษาไทย](getting-started.th.md) · [Capabilities](capability-matrix.md) · [CLI](cli-reference.md) · [Upgrade notes](../CHANGELOG.md)

Use a trusted checkout with the .NET 10 or 11 SDK. Run from the repository root. MSBuild can execute project code. The examples use Bash, a global tool and a single-target SDK project. Replace `src/Shop.Domain/Shop.Domain.csproj` with your actual path.

## Install Preview 2

The [published package pair](https://github.com/codehardth/CH-Architecture/actions/runs/52541298235) is `CH.Architecture` and `CH.Architecture.Purity` version `0.1.0-preview.2`. Use one source for both.

1. Configure the [GitHub Packages feed](ci-cd.md#github-packages-access) for the consumer and supply the read token outside version control. Alternatively, download **CH-Architecture-product** from that run and extract both packages and `manifest.json` to an empty folder. For this alternative, register the folder once with `dotnet nuget add source "$HOME/ch-product" --name ch-product`. Keep it available for restore.
2. From the directory where the feed is configured, run the commands below. For an existing global installation replace `install` with `update`. Teams using local manifests can [pin the local tool](ci-cd.md#install-and-initialize) and use `dotnet tool run ch-arch`.

```bash
dotnet tool install --global CH.Architecture --version 0.1.0-preview.2
export PATH="$HOME/.dotnet/tools:$PATH"
ch-arch --version
```

Check that the CLI prints `0.1.0-preview.2`. If upgrading a configured project, update its analyzer reference or central package version too. Restore packages and [compare the old baseline](baseline.md#preview-2) before accepting changes. A CI build from `main` may have a different version.

## Start with a report

```bash
project=src/Shop.Domain/Shop.Domain.csproj
ch-arch adopt --project "$project" --format html > adoption.html
```

Open the file even when the command returns 1 or 3. The report shows the current verdict, categories and unresolved decisions. With no policy, the initial scan uses Strict and a bundled analyzer. A preview leaves the project, policy and baseline untouched. Restore and build can write files such as `obj/` and `bin/`. Exit 2 means the scan or requested operation failed.

For a [working example with expected counts](examples.md), start in a separate empty folder. To explore only the [entity evidence](discovery.md), use `ch-arch discover --project "$project" --format html > discovery.html`. A successful discovery can still leave conflicts to review.

## Enable checks

Run `init` once if the project has no policy. It writes `architecture.yaml` and may add an analyzer reference. Review both changes before committing.

```bash
ch-arch init --template fcis --project "$project"
git status --short
ch-arch validate
ch-arch check --format html > architecture.html
```

`validate` checks configuration. `check` evaluates the selected project. Exit 0 passes, 1 blocks, 2 means incomplete and 3 requests review. Inspect [the diagnostic and suggested test](diagnostics.md) before deciding how to fix the code.

| Next decision | Where to go |
|---|---|
| Which entities should qualify for Pragmatic review? | [Compare policies before approval](ddd-guide.md) |
| How can we keep working with known findings? | [Review the first baseline](adoption.md) and use [baseline diff](baseline.md) locally |
| What should block a PR? | [Compare committed snapshots](ci-cd.md#pull-request-gate) and [review protected changes](agents.md#guarded-pr-comparison) |
| Are dependencies allowed across the solution? | [Create a separate solution policy](policy-reference.md#solution-dependencies) for direct references and cycles |
| How do we compare several repositories? | [Collect check and gate JSON for a dashboard](dashboard.md) |

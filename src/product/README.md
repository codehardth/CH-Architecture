# CH.Architecture

Install the CLI and restore the private analyzer from the same feed at the same exact version.
Run in a trusted repository with the .NET 10 or 11 SDK. The CLI checks a single C# Core project in Release.

Configure the trusted source, set `version` from its `manifest.json` and run `dotnet new tool-manifest` once if the repository has no tool manifest.

```bash
dotnet tool install CH.Architecture --local --version "$version"
dotnet tool run ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
dotnet tool run ch-arch check --format json
```

The default strict policy blocks forbidden operations (FC012) and requests review for unresolved calls (FC012U).
Exit codes are 0 for pass, 1 for block, 2 for an incomplete check and 3 for review.
Keep the analyzer feed available during restore. Commit the tool manifest, analyzer package reference and architecture.yaml.

[Installation and release guide](https://github.com/codehardth/CH-Architecture/blob/main/docs/product.md)

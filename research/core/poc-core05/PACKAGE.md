# CH.Architecture · CORE05 preview

Use the .NET 10 SDK or later and a trusted C# repository. Configure a NuGet source containing both CH.Architecture and CH.Architecture.Purity at the same preview version. The CLI adds or reuses a compatible private analyzer reference in the selected Core project and writes architecture.yaml.

```bash
dotnet tool install --global CH.Architecture --prerelease
ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
ch-arch check
ch-arch check --format json
ch-arch check --format sarif
```

Check one single-target SDK-style project from the repository root. FC012 reports forbidden operations. FC012U requests human review. FC012G summarizes generated code until its generator is accepted. Exit codes are 0 for pass, 1 for block, 2 for incomplete checks and 3 for review. Treat every nonzero result as requiring attention.

[Setup and limitations](https://github.com/codehardth/CH-Architecture/tree/main/research/core/poc-core05)

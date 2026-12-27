# CH.Architecture · CORE05 preview

Use the .NET 11 SDK and a trusted C# repository. Configure a NuGet source containing both CH.Architecture and CH.Architecture.Purity at the same preview version. The CLI installs the private analyzer reference in the selected Core project and writes architecture.yaml.

```bash
dotnet tool install --global CH.Architecture --version 0.1.0-core05.1
ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
ch-arch check
ch-arch check --format json
ch-arch check --format sarif
```

Check one single-target SDK-style project from the repository root. FC012 reports forbidden operations. FC012U requests human review. Exit codes are 0 for pass, 1 for block, 2 for incomplete checks and 3 for review. Treat every nonzero result as requiring attention.

[Setup and limitations](https://github.com/codehardth/CH-Architecture/tree/main/poc-core05)

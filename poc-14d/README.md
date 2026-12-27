# POC-14D · Central package management and the .NET 10 SDK

Can a team install the CORE05 preview in an existing repository that pins versions in `Directory.Packages.props` and has only the .NET 10 SDK, without editing that repository first?

## Result

Yes. Init changes the selected project file and adds `architecture.yaml`. Shared files stay as the team wrote them. [Eight cases](results/evidence.json) pass with the same package files on a machine without .NET 11. The packages also pass the [CORE05](../poc-core05/README.md) and [CORE06](../poc-core06/README.md) suites on .NET 11.

| Repository | What `ch-arch init` does |
| --- | --- |
| No central management, or a `Directory.Packages.props` that does not turn it on | Adds a reference with `Version` |
| Central management | Adds a reference with `VersionOverride` |
| Central management with an entry for `CH.Architecture.Purity` at this version | Adds a reference without a version and leaves the entry in charge |
| Entry at another version | Stops and names the file |
| `CentralPackageVersionOverrideEnabled` is `false` | Stops and prints the entry to add |
| Several target frameworks, also when an imported file sets them | Stops |

Init asks MSBuild for these settings, so it sees what `Directory.Build.props` and other imports decide. A refused init changes nothing.

On an untouched copy of the backend from the [first domain trial](https://github.com/codehardth/CH-Architecture/pull/30), init and the first check took 16 seconds. The check reported 957 entries, the same as before. That run used the local .NET 10 SDK, a stand-in for the C# 15 union and a generator built from source.

## How both SDKs are served

- **Analyzer.** A compiler loads an analyzer only if it is at least as new as the Roslyn the analyzer was built against. [global.json](../poc-core05/Analyzer/global.json) builds it with the first .NET 10 feature band. The .NET 11 SDK loads the same file.
- **CLI.** It targets .NET 10 and rolls forward to a newer runtime when that is the only one installed. The C# 15 compiler still builds it. [Union.cs](../poc-core05/Cli/Union.cs) declares the two union types that .NET 10 lacks.
- **Decision engine.** The CLI compiles the CORE03 sources instead of referencing the .NET 11 assembly. CORE03 keeps its own project, analyzer and tests.

When a build ends before the compiler reports, the CLI now repeats the first error, such as `NU1101` for a missing package.

## Reproduce

With both SDKs and Python 3.12 run `python3 poc-14d/verify.py` from the repository root. It packs both packages and runs every case. To test packages built elsewhere on a machine without .NET 11, pass their folder.

```bash
python3 poc-14d/verify.py --feed path/to/packages
```

The [workflow](../.github/workflows/poc-14d.yml) does both. Its second job installs only the .NET 10 SDK and fails if any .NET 11 component is present.

## Limits

- .NET 9 and earlier SDKs cannot load the analyzer. A project may still target an older framework if a .NET 10 SDK builds it.
- Visual Studio builds run on .NET Framework and are untested.
- NuGet raises NU1507 when central management meets several web sources without source mapping, and it fails the restore if warnings are errors. The local folder in the quick start does not count as a web source.
- Repositories that restore in locked mode must update `packages.lock.json` after init.
- Projects with several target frameworks remain unsupported.

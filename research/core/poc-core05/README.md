# POC-CORE05 · Install CH.Architecture in another repository

ติดตั้งจากแพ็กเกจ NuGet สองไฟล์แล้วรัน `ch-arch init --template fcis` ใน repo ของแอปได้เลย รุ่นทดลองนี้ตรวจ FC012 และ FC012U เฉพาะโปรเจกต์ C# ที่เลือกเป็น Core ส่วน Shell ยังเรียกนาฬิกาและทำ I/O ได้ตามปกติ

## Quick start

Use a trusted C# repository and the .NET 10 or 11 SDK (tested on Linux x64). Download **CH-Architecture-CORE05** from a successful [workflow run](https://github.com/codehardth/CH-Architecture/actions/workflows/poc-core05.yml). Extract the two .nupkg files together to a new, stable directory outside the application. Each CI build has its own version, such as `0.1.0-core05.1.12`, because NuGet reuses a cached package when the version is unchanged. This preview uses a local feed. It has no public NuGet release.

From the application root, set `feed` to that absolute directory. Register it once for NuGet restore if both packages are not already on your configured feed. The example adds a user-level source. If the application's NuGet.Config clears inherited sources, add the source to that configuration instead. Keep the feed available for subsequent restores.

```bash
feed="$HOME/ch-core05"
dotnet nuget add source "$feed" --name ch-core05
dotnet tool install --global CH.Architecture --source "$feed" --prerelease
export PATH="$HOME/.dotnet/tools:$PATH"
ch-arch init --template fcis
ch-arch check
```

Review the diff. Init creates `architecture.yaml` and adds one exact-version `CH.Architecture.Purity` reference with `PrivateAssets="all"` or reuses a compatible reference from Release imports. Under central package management it uses `VersionOverride` or your own entry in `Directory.Packages.props`. Repeating it preserves compatible files and edits to the unresolved policy. A conflict stops initialization. After installing a newer build, set the reference to the version shown by `ch-arch --version`. Auto-selection prefers one project called Core or ending in .Core, then falls back to a sole C# project. In a large repository select explicitly on the first run.

```bash
ch-arch init --template fcis --project src/Shop.Core/Shop.Core.csproj
```

The new profile describes one project. Paths are relative to the directory containing the policy. Run all commands there.

```yaml
version: 1
profile: fcis-core
project: "src/Shop.Core/Shop.Core.csproj"
unresolved: review
```

## Entity state changes

Strict is the default. To ask for review of direct state changes in a specific class, append the following section to the manifest.

```yaml
purity:
  profile: pragmatic
  entities: [Shop.Order]
```

The CLI reports eligible writes as FC012M. Review returns exit 3, or exit 1 with `unresolved: block`. A name that matches no eligible class gives SPEC007 at its line. Under this profile an ordinary `dotnet build` reports findings as information, so keep `ch-arch check` in CI as the gate. Check the [POC-14B comparison](../../fcis/poc-14b/README.md) for scope, examples and limitations.

## Verify enforcement

After a clean check, temporarily add the following class to a compiled .cs file in Core.

```csharp
internal static class ClockProbe
{
    public static System.DateTime Now() => System.DateTime.UtcNow;
}
```

Expect exit 1 with FC012, a file, a line and a column. Remove the probe and rerun to obtain exit 0. In real code, read the clock in Shell and pass the time into Core. To try FC012U, use an indirect call such as `static int Invoke(System.Func<int> f) => f();`. Set `unresolved: block` to block that finding in the CLI. Compiler warnings promoted by the project count as errors.

| Exit | Status | Meaning |
| --- | --- | --- |
| 0 | pass | Both rules ran and reported no findings |
| 1 | block | A forbidden operation or strict policy violation |
| 2 | check-failed | Bad configuration, build failure or missing or suppressed analyzer evidence |
| 3 | review | An unresolved operation requires a decision |

Under the default Strict profile a native `dotnet build` fails on FC012 even without the CLI. Use the CLI for policy decisions and evidence checks. For machine-readable output, redirect stdout. Keep nonzero exits visible to CI.

```bash
ch-arch check --format json > architecture.json
ch-arch check --format sarif > architecture.sarif
```

JSON uses schema `ch.architecture/1`. SARIF 2.1.0 puts the decision in `runs[0].properties.status`, the exit in `invocations[0].exitCode` and findings in `results`. Locations are one-based. A rejected configuration has a SPEC or CLI code. Missing compiler telemetry or a resolved analyzer package version that differs from the CLI produces AR006. A suppression in source also produces AR006 with the file and first line for each rule. FC012G is described under [Generated code](#generated-code). Run `dotnet build -c Release` on the selected project to investigate restore or compiler failures.

### Large reports

A report lists every finding until it reaches 16 MiB. Beyond that it holds one entry per file and rule with a `count`, and a `summary` with the real totals. The decision and exit code stay the same. See [POC-14C](../../fcis/poc-14c/README.md).

### Generated code

Source generators write code that nobody in the application can fix. Their findings use FC012G, appear once per generator and leave a native build alone. The first check reports `review` with the generator, the number of findings and the first location.

After reviewing a generator, accept it by assembly name.

```yaml
acceptedGenerators: [Vogen, System.Text.RegularExpressions.Generator]
```

An accepted generator no longer affects the result. Its counts stay in `generated` in JSON, in `runs[0].properties.generated` in SARIF and in the text output, so a jump after an upgrade remains visible. Any other generator still needs review. `unresolved: block` blocks it.

The analyzer records the physical source tree and its coordinates before any `#line` mapping. The CLI compares this path to the compile items from the same build. Only output that the compiler places in the generator directory counts. An `<auto-generated>` header changes nothing. A compiled file placed in that directory by hand fails with AR006, and so does turning FC012G off through NoWarn or an analyzer config.

### Consumer CI

Commit the initialized policy and project. Configure the runner with the SDK and the same trusted NuGet source. Replace VERSION with the output of `ch-arch --version`. This GitHub Actions step preserves failure status and collects both formats even when a check blocks.

```yaml
- name: Check Core
  shell: bash
  run: |
    dotnet tool install CH.Architecture --tool-path "$RUNNER_TEMP/ch" --version VERSION
    json=0
    sarif=0
    "$RUNNER_TEMP/ch/ch-arch" check --format json > architecture.json || json=$?
    "$RUNNER_TEMP/ch/ch-arch" check --format sarif > architecture.sarif || sarif=$?
    if [ "$json" -ne "$sarif" ]; then exit 2; fi
    exit "$json"
- uses: actions/upload-artifact@v4
  if: always()
  with:
    name: architecture-reports
    path: |
      architecture.json
      architecture.sarif
```

### How it works

The CLI uses the [CORE02 YAML reader](../poc-core02/Reader/Document.cs), the [CORE03 decision engine](../poc-core03/Core/Fcis.cs) and the [CORE04 process protocol](../poc-core04/README.md). A built-in adapter runs in a separate process under the consumer directory. The CLI validates the selected project, coverage and decision against the returned findings. A fresh compiler SARIF path per check prevents an old report from satisfying a later invocation. The package requests compiler telemetry only for the selected project during a CLI scan.

The check targets the selected project's Release compilation, including generated code. Use a UTF-8 SDK-style, single-target .csproj. The template declines several target frameworks. [Central package management](../../fcis/poc-14d/README.md) is supported. MSBuild can run arbitrary targets. Use trusted projects and package feeds. A pass does not prove mathematical purity or verify the full dependency graph, union rules, other projects or the seven-slot POC-13 profile.

## Reproduce the adoption test

From this directory in the framework checkout run `python3 verify.py` with .NET 11.0.101, a .NET 10.0.1xx SDK, Python 3.12 and Git. Only packaging and the test harness require this checkout. The two consumers are new Git clones in a separate temporary directory. They receive both packages from a local folder with other sources cleared. The script checks a real Shell-to-Core reference, preserves existing project comments, UTF-8 BOM and line endings, and exercises suppression, generated and look-alike files, entity factories, build versions, missing analyzers, malformed policies and incompatible projects.

[Recorded evidence](results/evidence.json) includes both measurements, exact commands, the observed diagnostic and regression names. Each trial starts at tool installation and includes the version check, two init calls, clean scan, injected clock read, failing scan, repair and successful rerun. Both must finish within 300 seconds. The warm run reuses package caches with a new checkout and tool directory. CI publishes its own timings with the packages and compares all deterministic results to the snapshot.

To replay the same cases against packages built elsewhere, run `python3 verify.py --feed path/to/packages`. The [product workflow](../../../.github/workflows/product.yml) uses this for the product packages. It skips only the `build-version` case, which checks how this directory packs.

These are scripted timings for a small fixture with a preconfigured local package source. They exclude creating the fixture, producing and downloading the package archive, SDK setup and human reading time. POC-14 will measure adoption in existing applications with a real feed and manual edits.

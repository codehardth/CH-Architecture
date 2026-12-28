# POC-CORE06 · Checking CH.Architecture with its own CLI

ตรวจโครงสร้างของโปรเจกต์ทั้ง 12 ตัวใน CORE01–05 และตรวจ purity เฉพาะ 3 โปรเจกต์ที่เป็น Core ด้วย Analyzer ที่โปรเจกต์อ้างอิงจริง จากนั้นติดตั้งแพ็กเกจที่สร้างจากโค้ดชุดเดียวกันแล้วตรวจซ้ำในสำเนาชั่วคราว ถ้าตัวตรวจหายไป ผลคือ `check-failed` แม้ build ผ่าน

[Project policy](architecture.yaml) · [Recorded results](results/evidence.json) · [Decision and scope](../poc-core01/ADR-CORE01-001.md) · [Workflow](../../../.github/workflows/poc-core06.yml)

## Run from the repository root

Use a trusted Linux x64 checkout with Python 3.12, the .NET 11.0.101 and 10.0.1xx SDKs and NuGet access for the initial locked restore.

```bash
python3 -m pip install PyYAML==6.0.3
python3 research/core/poc-core06/verify.py --check
```

The command inspects the project graph, rebuilds the three Cores, injects one clock read into a disposable copy and runs the installed tool. The clock read must be reported, so an analyzer that runs without reporting anything fails here too. Omit `--check` for the full CI suite, including every mutation test, clean reruns and a comparison with the committed evidence.

```bash
python3 research/core/poc-core06/verify.py
```

Read `research/core/poc-core06/.work/report.json` for the current result. The exit code is 0 for pass, 1 for a policy block, 2 for incomplete verification and 3 for review. The checked projects promote warnings to errors, so FC012U currently blocks. It indicates unresolved behavior. CI treats every nonzero exit as failure and uploads the current report, including on failure. When only the committed evidence is out of date, `detail` lists the differences and `actual` holds the complete current result.

## What is enforced

| Scope | Boundary |
| --- | --- |
| CORE01 Core | The comparison fixture's Gate.Decide remains isolated. |
| CORE02 Core | Typed specification and Consistency.Validate stay free of YAML and file access. |
| CORE03 Core | Engine.Decide and DecidePurity compile the CORE02 model as linked source. No runtime project, assembly or package references are allowed in these three Cores beyond platform references. |
| Five Shell projects | CORE01 CLI, CORE02 Reader, CORE03 Shell, CORE04 Host and CORE05 CLI may orchestrate I/O. Their project edges, linked C# files, packages and shared frameworks must match the manifest. A shared framework such as ASP.NET Core needs a `frameworks` entry, whether it comes from a reference or from another SDK. |
| Two analyzer builds and two test projects | The source and packaged analyzers must compile the repository's CH.Purity sources. Roslyn references belong to those analyzer builds. Tests have declared project edges. |

The graph covers 12 projects and 29 distinct repository C# files in this snapshot. The same file may be compiled into more than one assembly. [boundaries.py](boundaries.py) compares the Release items evaluated by MSBuild, including imports, with the declared inventory. It checks local source inclusion independently of the project's Compile list. A reference with OutputItemType=Analyzer must also set ReferenceOutputAssembly=false.

### Why the two builds matter

1. The original projects build unchanged with their existing source analyzer. The existing [telemetry target](../poc-core05/Analyzer/CH.Architecture.Purity.targets) supplies a fresh SARIF destination and enables execution reporting. It does not add an analyzer. The gate checks the actual analyzer path, platform reference metadata, compiled source inventory, execution telemetry for FC012 and FC012U, suppression settings, diagnostics and build exit.
2. [verify.py](verify.py) builds both CORE05 packages from this checkout and installs the exact CLI version in an isolated directory with a fresh package cache. In a disposable copy it swaps only the analyzer reference via `ch-arch init --template fcis --project Core/Core.csproj`. It compares the Core source bytes to the originals, then calls `ch-arch check --format json`. This exercises the packaged analyzer, CLI, protocol and policy engine together. Installation cannot repair a missing source analyzer before the original checks run.

## Regression evidence

| Deliberate change | Expected outcome | Cases |
| --- | --- | ---: |
| Imported Release-only Core → Shell edge, package in Core, analyzer as runtime dependency, DLL added immediately before compilation, ASP.NET Core in Shell through a reference or the Web SDK | AR004 · block | 6 |
| Linked Shell file, excluded Core source, unlisted project | AR003 · block | 3 |
| Clock read during source build, clock read and file I/O through the package | FC012 · block | 3 |
| Invocation through an opaque callback | FC012U · block | 1 |
| Source generator added to Core | FC012G · review | 1 |
| Missing source analyzer, late removal before compilation, removed package analyzer, analyzer that runs but reports nothing, suppressed generated clock read, NoWarn, outdated evidence | AR006 · check-failed | 7 |
| Relabelled Core or duplicate YAML version | SPEC004 or SPEC002 · check-failed | 2 |

Each mutation is applied to a temporary copy or an in-memory policy and must be rejected by its expected rule. The suite checks the diagnostic location for the seeded C# operations. All three clean CLI scans must pass again after the mutations. A failed probe fails the suite.

For a deliberate inventory change, review the manifest and the report before running `python3 research/core/poc-core06/verify.py --record`. Recording still requires every live check and probe to pass. Review the evidence diff with the source change. CI never records a new baseline.

## Limits

This is a Release check for the .NET 11 framework experiments. External consumers, historical POCs, Python and Node adapters, Debug builds and the separate .NET 10 project are outside the project inventory. The two analyzer builds include the shared CH.Purity sources. The packaged analyzer and CLI target .NET 10, declared with `target` in the manifest. Only Core is subject to purity checks. The other projects receive structural checks. Reflection, dynamic loading and arbitrary MSBuild code can evade static evidence. An actor able to change the verifier, workflow and expected results together still requires independent review. A passing run is evidence for the checked scope and fixtures.

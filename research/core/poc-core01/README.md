# POC-CORE01 · Python and C# .NET 11 on one architecture gate

**ผลสรุป** ทั้งสองภาษาตัดสินตรงกันครบ 16,492 กรณี เลือก C# สำหรับ Core ใน CORE02–03 เพราะใช้ CH.Purity ตรวจตัวเองได้ตั้งแต่ build ส่วน Python เปิดโปรเซสได้เร็วกว่าและใช้หน่วยความจำน้อยกว่า จึงเก็บไว้เป็นเครื่องมือทดสอบและอ้างอิง

[Decision record](ADR-CORE01-001.md) · [Correctness](results/correctness.json) · [Raw measurements](results/benchmark.json) · [Roadmap](../../../ROADMAP.md#framework-implementation)

## What is compared

The smallest cross-language decision already exercised by [POC-13](../../fcis/poc-13/gate.py) is how to combine mandatory checks. Each candidate receives identical UTF-8 JSON. One case consists of seven ordered triples containing check name, status and integer exit code. The order is backend, frontend, database, REST, gRPC, SSE and WebSocket. The precedence is check-failed (2), block (1), review (3), pass (0). Taking the largest exit code would give a wrong answer.

[Python](gate.py) separates a decision function from stdin and stdout in one script. In C#, the [shell](Cli/Program.cs) parses JSON and passes typed records to [Core](Core/Gate.cs). Each standalone CLI consumes one line, prints a verdict/code token and exits with that code. In batch mode one line holds an array of cases. The worker returns space-separated tokens and exits zero on successful transport, including batches containing blocks. Use single mode for an individual gate.

| Shared suite | Cases | Expected result source |
|---|---:|---|
| Replay | 26 | Recorded [POC-13 outcomes](../../fcis/poc-13/results/evidence.json), with codes reconstructed from statuses |
| Exhaustive | 16,384 | Maximum severity rank across 4⁷ combinations, cross-checked against POC-13 decide |
| Invalid input | 19 | Reject missing, extra, reordered, malformed and mistyped checks |
| Inconsistent exit | 63 | Three non-failure statuses × three wrong codes × seven slots must fail |
| Total | 16,492 | Zero mismatches in both candidates |

[The harness](suite.py) sends only inputs to each candidate and compares all output bytes with the independent key. It also verifies four actual process exits and empty and malformed input per program. These checks use normalized results. They do not rerun seven analyzers, parse architecture YAML or validate arbitrary hostile JSON. The matrix contains many failures and is not a frequency model for a real project.

## Observations

Linux x86-64, Xeon Platinum 8573C, CPython 3.12.16, SDK 11.0.101, runtime 11.0.1, DOTNET_PROCESSOR_COUNT=2. Each cell reports median / nearest-rank p95 milliseconds per request across 30 paired rounds with alternating order.

| Workload | Python | C# .NET 11 |
|---|---:|---:|
| New process, one passing case | 31.73 / 82.88 | 42.87 / 73.74 |
| Warm worker, 26 replays | 0.171 / 0.699 | 0.270 / 1.547 |
| Warm worker, 16,492 cases | 89.93 / 132.69 | 60.71 / 132.74 |
| Peak RSS for warm replay (KiB) | 7,400 | 27,688 |
| Peak RSS for warm full suite (KiB) | 64,424 | 149,808 |
| Application payload (bytes) | 1,562 | 13,850 |

A cold run includes launch through process exit with ordinary OS caching. Warm runs use separate persistent workers per workload with eight warmups. Wall time includes pipes, JSON, decisions and output. Every reply is checked. Linux VmHWM is read after the timed requests, before the worker exits. Peak RSS includes each runtime. Timing noise and allocation behavior on this single host limit extrapolation. CI only verifies semantics and self-checks.

Deployment assumes interpreters or runtimes already installed. The Python script uses the standard library. The .NET framework-dependent Release publish includes two DLLs and two JSON files, without apphost, symbols or analyzer. The script is 55 lines compared with 33 Core and 50 shell lines plus project files. Those counts describe editing surface only. C# adds explicit record and enum types and a compile-time boundary. Python keeps the mapping compact. Both require coordinated edits to add a check, including its protocol, replay fixtures and oracle.

## First self-check

[Core.csproj](Core/Core.csproj) attaches [the repository's analyzer sources](../../../src/CH.Purity/) via a build-only project using SDK Roslyn. Warnings are errors here. [The self-check](selfcheck.py) rebuilds the candidate and adds one temporary source at a time, requiring the expected diagnostic at that file.

| Probe | Observed build result |
|---|---|
| Real Core before and after probes | Clean |
| DateTime.UtcNow | FC012, blocked |
| Unknown delegate | FC012U, review promoted to build error |
| Array.Length | FC012U, conservative review. Future clean classification is allowed |

The actual Core counts rows in the traversal without exemptions. The check covers the C# policy project only. The CLI, Python harness, analyzer implementation and full dependency graph remain outside this gate. CORE06 broadens coverage.

## Reproduce on a trusted Linux checkout

Use Python 3.12 and SDK 11.0.101. PyYAML is needed to load the old POC-13 reference in the harness. Run from the repository root.

```sh
cd research/core/poc-core01
python3 -m pip install PyYAML==6.0.3
python3 selfcheck.py
python3 suite.py
DOTNET_PROCESSOR_COUNT=2 timeout 180 python3 benchmark.py
```

The last command replaces the local benchmark snapshot. To review a deliberate protocol change, regenerate correctness with `python3 suite.py --record` and inspect the diff. Ordinary verification reads the committed snapshot.

# POC-DISC09 · Timing

[Experiment](../README.md) · [Script](../Benchmark.cs)

One run on a shared 4-core Linux container with .NET SDK 10.0.116 and OPA 1.23.3. Values are medians after warm-up. Compare the columns with each other, not with another machine. CI does not check these numbers.

| Facts | C# engine | C# with JSON in and out | OPA evaluation | OPA over HTTP |
|---:|---:|---:|---:|---:|
| 9 | 0.011 ms | 0.046 ms | 3.18 ms | 4.00 ms |
| 100 | 0.090 ms | 0.276 ms | 33.54 ms | 36.51 ms |
| 1000 | 1.012 ms | 4.954 ms | 340.78 ms | 361.18 ms |

"OPA evaluation" is the time the server reports for the query itself. The Rego is a direct port and was not tuned.

Starting a process for one small snapshot, averaged over 20 starts:

| Command | Time |
|---|---:|
| `opa eval` with this policy | 33 ms |
| `dotnet Disc06.dll` with its YAML policy | 278 ms |

The second command also reads YAML and builds the snapshot from raw evidence, so the two rows show start-up cost and not engine speed.

# POC-14K · Cross-layer purity analysis

[Phase 3 controls](verify.py) · [Synthetic evidence](results/evidence.json) · [Callback binding](../poc-14l/README.md) · [Private replay protocol](../poc-14o/README.md)

The three-project fixture enters through Application, calls Adapter and reaches Domain. [Trace.cs](Trace.cs) follows Roslyn operations across compilation references. A step records the member being called and the caller's physical file, line and column. Source-call evidence ends with the definition. [Core](Core/Rules.cs) applies the verdict to materialized evidence under the existing purity analyzer. The Shell handles project evaluation, reading, binding and serialization.

| Entry | Observation | Decision |
|---|---|---|
| Pure | Calculate calls Double | Pass |
| HiddenClock | Clock calls Read, which reads DateTime.UtcNow | Block |
| HiddenWrite | Save reaches a static field increment | Block |
| Shell | Print writes to the console in an explicit shell entry | Pass |
| HiddenIo | The same I/O under a decision entry | Block |

Eight [additional controls](fixtures/Application/Controls.cs) run separately from the eleven reference entries. They check a mutable field on the right of an assignment, a clock name inside `nameof`, ID generation with an explicit timestamp and five [callback binding cases](../poc-14l/README.md). The verifier checks the ID path across assemblies and confirms the clock name contributes no clock read to layer totals.

## Run all six experiments

Use a trusted isolated checkout with .NET SDK 10.0.1xx and Python 3.12. From this directory run the following commands. No private input or broker is needed.

```sh
dotnet build -c Release
dotnet build ../poc-14m -c Release
python3 -B verify.py
```

The verifier builds the fixture solution, checks the selected paths and [14O coverage](../poc-14o/README.md), and runs [14M](../poc-14m/README.md), [14N](../poc-14n/README.md) and [14P](../poc-14p/README.md). It compares the reference results against the checked-in snapshot. Use `--write` only for an intentional fixture update.

For a detailed report choose a new local directory under .work.

```sh
python3 ../poc-14o/solution.py fixtures/Study.sln .work/example
dotnet bin/Release/net10.0/Probe.dll .work/example/manifest.json entries.json
```

[Entries](entries.json) use assembly names and documentation IDs with an explicit decision or shell scope. A block takes precedence over unresolved paths. The tool reports possible source paths, including conditional ones. Recursion, deep paths, unresolved dispatch and unsupported properties need review. Pass means the selected rules observed no forbidden operation. Implicit compiler calls, arbitrary operators, initialization, reflection and dynamic flows are outside the proof. The probe exits 0 for a completed measurement even when a fixture contains a block. An incomplete graph exits 2. No Product policy changes.

# POC-DDD01 · Bounded context discovery

The [synthetic map](map.json) has 13 types. Ten assignments have supporting relationships, two have only a namespace clue, and one has conflicting evidence. All 13 results matched the fixture. This is an offline experiment. A domain owner has yet to confirm a real map.

| Observation | Interpretation |
|---|---|
| Modules contains both Sales.Order and Billing.Order | Preserve assembly and fully qualified type identity. A short name is insufficient. |
| Worker.Checkout takes Sales.Order and publishes OrderPlaced | Sales spans two projects. |
| Billing.Receiver handles OrderPlaced | A consumer can depend on another context's contract without joining it. |
| Shared.IRelay publishes OrderPlaced | The message provides a candidate even without a context term. Switching its payload changes the candidate. |
| Shared.IArchive stores types from both contexts | Return a conflict. Moving the store to Billing also exposes a conflict for the foreign payload. |

## Run

From this directory use a .NET 10.0.1xx SDK and Python 3.12.

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet bin/Release/net10.0/Discovery.dll fixtures > /tmp/ddd-review.json
python3 verify.py
python3 phase1.py
python3 phase2.py
```

The executable accepts a source directory and an optional [research policy](../poc-ddd06b/README.md). It reads architecture.yaml there if present. The verifier loads labels separately and exercises [DDD06](../poc-ddd06/README.md) in the same run. A malformed compilation returns exit 2 with no map. The optional [reviewed model](../poc-ddd07/README.md) supplies confirmed boundaries separately from marker and purity settings. [Ownership evidence](../poc-ddd06d/README.md) and [root conflicts](../poc-ddd06e/README.md) remain available without a model. The verifier checks that discovery never writes them.

[Program.cs](Program.cs) builds simple project references in memory. [Extract.cs](Extract.cs) binds symbols with Roslyn and records the relative file and physical line of each observation. [Contexts.Infer](Core/Contexts.cs) ranks explicit namespace terms, storage contracts and dependencies. A store in a competing context triggers review. The same report includes the aggregate candidates. Like DISC01, keep evidence distinct from policy. These DDD relations use a separate experimental schema.

Supported inputs are disjoint, uniquely named, package-free C# project folders with explicit or standard SDK implicit usings, default compile items and unconditional project references. The compiler uses the shared runtime and project references. Packages loaded by the discovery tool, including YamlDotNet, are unavailable to the project. No MSBuild evaluation, generated sources, reflection, runtime broker bindings or database inspection. A ProjectReference needs one literal Include path with no extra metadata. Invalid references, split declarations and disabled default compile items fail with exit 2. The first parameter of Save, Publish or Handle is a convention. Calls use the bound parameter position even with reordered named arguments. The map links named source types to their declarations, including generic definitions. Array payloads are outside this model. Namespace terms and private storage are clues. Partial declarations and ambiguous graphs need further work. Review event ownership, persistence authority and terminology with the domain owner before adopting a map. Keep private reports outside Git.

# POC-DDD11 · Domain service classification

[Service fixture](Services.cs) · [Roslyn capture](probe.py) · [Classification](services.py) · [Run Phase 5](../poc-ddd10/README.md#run-phase-5)

The fixture places price calculation and file persistence behind several entry points. [14L](../../fcis/poc-14l/README.md) binds the actual delegates and emits source traces. The fixture is compiled and inspected only. No file-writing service executes.

| Entry | Observation | Classification |
|---|---|---|
| Calculate | Calls Price | Calculation |
| Persist | Calls Store, reaches file I/O | Persistence |
| Coordinate | Delegates to Calculate and Persist | Shell orchestration |
| Fixed | Price with an identity callback | Calculation |
| Hidden | Price with a callback to Store | Review hidden I/O |
| Mixed | Calls Price and Store directly | Review mixed responsibilities |
| Unknown | A caller supplies the callback | Review unresolved dispatch |
| Recursive | Calls itself and Price | Review unresolved recursion |

The graph preserves the recursive call site as an unresolved effect. A probe verdict of `review` also requires review even if the graph reaches a known calculation.

Queries inspect immediate calls, transitive targets and direct or nested effects. A callback argument and its invocation may identify the same method. Each entry gets an isolated graph so the fixed callback cannot inherit the Store target. The sample declares known calculation and persistence methods and shell scopes. It does not classify unfamiliar services from their names or establish purity for arbitrary dependencies.

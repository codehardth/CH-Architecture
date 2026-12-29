# POC-DDD02 · Bounded context dependency

[Run the five experiments](../poc-ddd03/README.md) · [Checks](boundaries.py) · [Reviewed fixture](reviewed.json)

The synthetic review lists context keys and permitted consumer, producer and fully qualified contract triples. Reversing the direction invalidates the exception. With no review, the same direct import remains unknown. The fixture assumes complete signatures for the checked entry points.

The graph distinguishes an imported model and a contract. Each method entry point checks both direct `Imports` and indirect `Calls+ Imports` paths. A confirmed violation on either path takes precedence over unresolved evidence. `DependsOn+` back to the start is a cycle suggestion. [DB05](../../database/poc-db05/README.md) supplies two independent executions for the storage bypass and shared read. An explicitly authorized read never licenses a write.

Results describe these selected C# entry points only. Reflection, virtual dispatch alternatives, unobserved local data flows and broader policy enforcement remain open. Cycle suggestions require review even when the graph has a concrete witness.

# POC-DDD07 · Aggregate boundary enforcement

[Access tracing](Access.cs) · [Reviewed model](ReviewedModel.cs) · [Decisions](../poc-ddd06e/Boundaries.cs) · [Executable controls](../poc-ddd01/phase2.py)

Run from `research/ddd/poc-ddd01` with the .NET 10.0.1xx SDK and Python 3.12.

```sh
dotnet restore --locked-mode
dotnet build -c Release --no-restore
python3 verify.py
python3 phase1.py
python3 phase2.py
dotnet bin/Release/net10.0/Discovery.dll ../poc-ddd07/fixtures
dotnet bin/Release/net10.0/Discovery.dll ../poc-ddd07/fixtures \
    --policy ../poc-ddd07/markers.yaml --model ../poc-ddd07/reviewed.json
```

The [YAML](markers.yaml) identifies root markers. Only the explicit [reviewed model](reviewed.json) supplies boundary approvals, directed reference restrictions and verified mapping pins. Use the exact assembly/type keys from discovery. Record the reviewer in `reviewedBy`. The caller is responsible for obtaining and trusting that review. The tool never searches the source tree for approvals. Missing model files, stale symbols, duplicate entries and changed mapping bytes fail with exit 2.

A complete report exits 0 and includes `boundaries` decisions for inspection. No policy is rewritten. The installed Product CLI, CI gate and Pragmatic mutation exceptions are unchanged.

| Labeled observation | With fixture review | Count |
|---|---|---:|
| Root adds a line or changes its units through the private list | Allowed | 2 |
| Replace a slot in a detached array | Allowed | 1 |
| Mutate a leaked child via method, increment, read-only wrapper or shallow copy | Violation | 4 |
| Mutate a leaked list directly or through a local alias | Violation | 2 |
| Keep a direct reference from Order to Invoice under the directed restriction | Violation | 1 |

All ten decisions matched. Without the review the nine writes go to Review and the reference is Unrestricted. The checks cover exact typed instance fields and properties across roots. The scalar ID, a read-only child method and a temporary local list produce no violation. A conflicting or unresolved edge cannot authorize a write. Removing just the reference rule restores Unrestricted.

The tracer follows simple property and method returns, list and array indexers, selected BCL calls and stable local aliases. Additional controls cover writes through generic `IList<T>` and `ICollection<T>` aliases of a traced live list, null-conditional access and individual deconstruction targets. When the initial receiver is known but the local may have been rebound, the write requires review. A child method must have a source-visible direct self-write. Unknown dispatch, arbitrary helper chains, custom collections, reassignments and paths exceeding the traversal limit may produce no finding. Absence of findings gives no proof of safety.

## Private Domain check

The same 160-file Domain input as [14H](../../fcis/poc-14h/README.md) was scanned without a reviewed model. Of 15 supported fields, seven had creation and insertion evidence sufficient to propose a child and eight remained unresolved. All 15 persistence paths were unknown. The 25 observed writes required review, including 14 without owner confirmation and 11 without resolved ownership. No violation was inferred. Domain-owner labels and mapping evidence are still pending.

Rechecking [14F](../../fcis/poc-14f/README.md) against the retained three 14H reports matched 566 write locations per policy. The previous totals of 30 candidate entities and ten conventional roots were unchanged. This replay checks Domain regression only. It does not measure the full solution or repeat the installed CLI timing benchmark.

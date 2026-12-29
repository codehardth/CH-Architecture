# POC-GRAPH04 · Incremental graph analysis

[Runner](incremental.py) · [Rebuild comparisons](verify.py) · [Phase 7 setup](../../ddd/poc-ddd03a/README.md)

Use a trusted JSON inventory listing every project, directed reference and input, including emitted C# and any config or generator inputs. Example inventory

~~~json
{"dataset":"shop","projects":{
  "domain":{"files":["Order.cs","Generated.g.cs"],"depends":[]},
  "app":{"files":["Use.cs","App.csproj"],"depends":["domain"]}
}}
~~~

~~~sh
python3 -B incremental.py "$ROOT" "$BASE_INVENTORY" "$BASE"
python3 -B incremental.py "$ROOT" "$HEAD_INVENTORY" "$HEAD" --previous "$BASE"
python3 -B verify.py
~~~

The cache fingerprints every listed byte, file name, reference list and scanner version. Each dirty project and all its transitive dependents are recomputed using both old and new reference graphs. Clean fragments are reused. The source reader rebinds each dirty project with its declared dependencies. The final pack rebuilds the node inventory and removes deleted sites. All outputs are private and scoped to one dataset.

Missing or unknown dependency lists force a clean scan with full visibility and partial coverage. Each run writes `coverage.json` beside the snapshot and prints the projects whose compilation has syntax errors. A dependent of an unreadable project is listed too, because its references may not bind. [GRAPH05](../poc-graph05/README.md) uses this file to separate a broken file from a removed dependency. Bad checksums, paths outside the root, ambiguous ownership and inconsistent datasets are rejected. A checksum detects accidental corruption. Only use trusted caches. The manifest must reflect actual changes. The runner cannot detect omitted inputs.

The experiment covers type declarations and references in every namespace. References are signature types, method calls and property access that resolve to listed source. Object creation, attributes and casts are not recorded. The context survey uses the same scanner but reads references only from layer namespaces. Generated files are supplied as already emitted bytes. The scanner uses a reduced compilation with no generator execution or evaluation of build options. It cannot replace project-accurate binding, infer missing references or establish runtime behavior. Parity means exact equality against a fresh run of this same reader.

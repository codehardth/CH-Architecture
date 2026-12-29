# POC-DDD03A · Context discovery and Phase 7

[Measurements](results/observations.md) · [Projection](contexts.py) · [Controls](verify.py) · [CI](../../../.github/workflows/poc-evolution.yml)

Five experiments share the existing in-memory graph. [GRAPH06](../../graph/poc-graph06/README.md) measures cost, [GRAPH05](../../graph/poc-graph05/README.md) compares revisions and [GRAPH04](../../graph/poc-graph04/README.md) rebuilds affected projects. DDD03A proposes groupings. [DDD16A](../poc-ddd16a/README.md) scores independent evidence. No product policy or gate changes.

## Build and verify

Start here with Linux x64, Python 3.12 and SDK 10.0.1xx.

~~~sh
dotnet build ../../graph/poc-graph01 -c Release -m:1
dotnet build ../poc-ddd03 -c Release -m:1
dotnet restore ../poc-ddd16 --locked-mode
dotnet build ../poc-ddd16 -c Release -m:1 --no-restore
python3 -B ../../graph/poc-graph06/benchmark.py --smoke
python3 -B ../../graph/poc-graph05/verify.py
python3 -B ../../graph/poc-graph04/verify.py
python3 -B verify.py -v
~~~

## Survey

Use one source checkout and a separate new output directory for each run.

~~~sh
python3 -B ../poc-ddd03/survey.py "$ROOT" "$PRIVATE/base"
python3 -B contexts.py "$ROOT" "$PRIVATE/source"
python3 -B contexts.py "$ROOT" "$PRIVATE/hybrid" --capture "$CAPTURE/manifest.json"
python3 -B ../../graph/poc-graph05/evolution.py "$PRIVATE/base/snapshot.json" "$PRIVATE/hybrid/snapshot.json" > "$PRIVATE/changes.json"
~~~

The default reader scans source without running project code. For a trusted checkout with one solution file, replace the capture option with `--trusted-solution` to run the 14O restore and build automatically. This may execute project targets. Only use a trusted capture from the same immutable checkout and SDK. The reader checks root, file containment and selected project binding. It discards all layer labels and uses the Domain, Contracts and Application project suffixes. The capture supplies build metadata. No context names, glossary, markers, mapping policy or reviewer labels are supplied. The scanner does not validate archive identity. Run 14O evidence validation separately.

## What is compared

- **A — Namespace.** Replay Phase 6 with the reviewed source reader and its Domain and Application convention.
- **B — Graph.** Group resolved type references by deterministic single-level modularity optimization on distinct undirected pairs. Ignore self-loops and isolated types. Limit to 30 sweeps. These structural clusters often divide one business module into many small groups.
- **C — Hybrid.** Recognize paired project namespaces ahead of the layer token, including nested features. Fall back to the Phase 6 seed convention. If a DDD16 report is available, join unique qualified types to proposed roots, child links and storage sites. Only an unambiguous owner can fill a missing Domain or Application seed. Preserve conflicting evidence and never propagate across arbitrary calls. Graph clusters that cross groups and those supporting a single group are shown separately. Clusters contribute support, while namespace and ownership evidence determine assignment.

All three use the same source inventory. A paired namespace can describe technical scaffolding. A repository associated with a log can create a spurious business context. The evidence status is qualitative. `conflict` takes precedence over every other status. `inferred-layer` means that no type reached the Domain or Application layer through its own namespace, and `inferredLayers` names the layer even when the status is `conflict`. Every result requires review, particularly an inferred application layer. The top-level graph is always partial. If there are no candidate groups, the summary has no graph.

The private directory contains source observations, partitions, review signals, a Mermaid proposal and, for nonempty maps, a snapshot with queries and witnesses. Store it outside Git.

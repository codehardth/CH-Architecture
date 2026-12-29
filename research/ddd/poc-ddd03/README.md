# POC-DDD03 · Context mapping and Phase 6

[Results](results/observations.md) · [Labels and checks](verify.py) · [Recorded fixture evidence](results/evidence.json) · [CI](../../../.github/workflows/poc-strategic-ddd.yml)

The five experiments use the [typed graph](../../graph/poc-graph01/README.md), its traversal engine and canonical snapshots. They reuse the scoped trial and CLI helpers from Phase 5. All outputs are review material. No product command, gate or default policy changes.

## Reproduce

Run from this directory on Linux with Python 3.12, SQLite and .NET SDK 10.0.1xx.

~~~sh
dotnet build ../../graph/poc-graph01 -c Release -m:1
dotnet build -c Release -m:1
python3 -B verify.py
python3 -B verify.py --export .work/example
~~~

The full run also executes [six regression tests](test_regressions.py) outside the scored controls. They cover conditional property reads, direct method imports, parallel grants, generic arguments on containing types, nested declarations in excluded types and relative survey paths. Run them separately with `python3 -B test_regressions.py -v`.

The optional export requires a new directory. It preserves the synthetic inputs, graph documents, saved queries, witnesses, databases and four Mermaid maps. Use `--write` only for an intentional refresh of deterministic fixture evidence. The verification process reloads each snapshot, checks its digest and fails on truncated results. Wall time and peak resident memory print separately for each experiment.

| Experiment | Evidence under test |
|---|---|
| DDD03 | Move the producer, move the consumer and remove the contract usage. Compare full upstream pairs and preserve another root with the same short names. |
| [DDD02](../poc-ddd02/README.md) | Direct import, helper path, direction, cycle, reviewed contract, missing review and two DB05 paths |
| [DDD05](../poc-ddd05/README.md) | DTO, enum, vendor code, translation and unknown inputs through a compiled mapping guarded by CH.Purity |
| [DB05](../../database/poc-db05/README.md) | SQLite authorizer, underlying table, shared reads, grant denials and committed state |
| [DDD04](../poc-ddd04/README.md) | Scoped term matches on command, event and type declarations with supplied meanings |

## Zero-configuration survey

Pass a trusted source root and a new private output directory. Relative paths resolve from the caller's working directory. No layer map, manifest, domain policy, database, credentials, build or package restore of the target is needed.

~~~sh
python3 -B survey.py "$SOURCE_ROOT" "$NEW_PRIVATE_OUTPUT"
~~~

[Roslyn](Program.cs) scans C# declarations, selected signatures, invocations and property accesses in one approximate compilation. It skips build directories, common test paths, selected generated suffixes and symlinks. It excludes file-local and conflicting declarations. It cannot reproduce each project's references, preprocessor symbols, generators, overload resolution or runtime dispatch. Unbound calls and signature components count as unresolved. These counters exclude unresolved member accesses and are not a recall denominator.

[Projection](survey.py) groups namespace seeds such as Shop.Sales.Domain and Shop.Domain.Sales by root and module. It requires both Domain and Application evidence and sets aside technical terms and one-sided seeds. This convention is a heuristic. Deeper roots, nested modules, shared kernels and unrelated modules with matching keys need human review. The independent survey makes no claim of full DDD01 assignment coverage.

A dashed arrow in `map.mmd` points from a consumer to a static dependency. A contract declaration plus a cross-context reference adds a solid upstream arrow in the opposite direction. The verifier cross-checks UpstreamOf against Exposes followed by reverse Consumes. These edges are inferred. Partnership, customer/supplier and other organizational patterns remain unknown. Cycles identify review candidates.

`map.json` includes isolated groups, weak seeds and counts by reference kind. When candidates exist, `snapshot.json` preserves relative source sites and `witnesses.json` contains shortest paths. The revision describes the extracted facts. The graph always carries partial coverage. Keep the whole survey output private.

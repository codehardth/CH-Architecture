# POC-GRAPH05 · Graph diff and architecture evolution

[Comparison](evolution.py) · [Controls](verify.py) · [Setup](../../ddd/poc-ddd03a/README.md)

~~~sh
python3 -B evolution.py "$BASE/snapshot.json" "$HEAD/snapshot.json" > "$PRIVATE/diff.json"
python3 -B verify.py
~~~

GRAPH03 verifies both snapshots. Compare only the same dataset with consistent revision labels and stable scopes. The comparator reports node and relation changes, including ownership and transaction membership. Repeated sites are grouped by scoped endpoints and relation. Ownership, vocabulary and sharing details distinguish policy facts. Only origin movement with identical evidence counts as location-only.

Reverse breadth-first search from each effect retains a shortest witness for each caller and evidence class. A new inferred path remains a review item. Changes to an evidence class can retire one witness and add another. A rerouted witness need not mean that all prior paths disappeared. The search handles cycles and does not resolve dynamic dispatch.

Both coverage flags are returned. If either graph is partial all changes are marked coverage-gap. When a snapshot comes from GRAPH04, the command reads the `coverage.json` beside it. A change that touches a project with syntax errors on either side is marked syntax-error instead, since the fact may only be unreadable. A missing fact is insufficient to claim a fix. A changed analyzer can change a snapshot of unchanged source. Keep each named result private. Provider drift remains under [DISC08](../../discovery/poc-disc08/README.md).

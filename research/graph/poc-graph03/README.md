# POC-GRAPH03 · Graph Serialization & Snapshot

[Codec](Snapshot.cs) · [CLI](../poc-graph01/Program.cs) · [Sample input](../poc-graph01/fixtures/billing.json) · [Reproduce](../poc-graph01/README.md#reproduce)

`pack` normalizes a dataset, revision, coverage flag, nodes and edges into a versioned JSON envelope. It collapses exact duplicates and orders the compact serialized records with ordinal string comparison. Distinct source locations or evidence labels remain separate. The SHA-256 field covers the normalized graph payload in the codec's compact UTF-8 representation. This integrity check detects accidental changes. It does not authenticate the source.

`unpack`, `join` and `query` validate the version, digest and canonical array order before use. The reader rejects unknown or duplicate fields, missing fields, invalid enum names, malformed locations, dangling endpoints and unsupported relation shapes. Repacking the unpacked graph reproduces the same snapshot. Whitespace outside string values is immaterial.

A join accepts only identical dataset and revision labels. Either partial input makes the result partial. Joining a snapshot with itself is idempotent. Joining two matching snapshots in either order gives identical bytes. Cross-revision comparisons belong to GRAPH05.

Success writes one JSON result to stdout and returns 0, including partial measurements. Invalid input writes a diagnostic to stderr and returns 2 without a partial JSON result. Version migration, storage retention, incremental updates and drift detection are future work. Keep real snapshots private because scoped identifiers and locations remain visible.

The canonical version is `ch.architecture.graph/1` for every original shape, including existing imports. New node kinds or edge shapes require `ch.architecture.graph/2`. Loading checks the version against the payload, including isolated nodes. A matching mixed-version join produces version 2. The [strategic checks](../../ddd/poc-ddd03/verify.py) exercise that join, a false downgrade and invalid endpoints alongside the original regression suite.

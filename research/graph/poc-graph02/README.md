# POC-GRAPH02 · Graph Traversal & Pattern Matching

[Traversal](Traversal.cs) · [Queries](../poc-graph01/fixtures/queries.json) · [Run](../poc-graph01/README.md#reproduce) · [Expected results](../poc-graph01/results/evidence.json)

Start at an exact scoped node. Each token consumes an edge. Prefix a relation with `<` for an incoming edge and append `+` to match one or more occurrences. Any other operator is rejected. A batch shares one index. Patterns contain 1–64 steps and the maximum traversal depth is 1–128 edges.

```json
[{
  "start": {"kind":"Method","scope":"Billing","name":"Issue"},
  "pattern": ["Raises", "<Handles", "Calls+", "HasEffect"],
  "maxDepth": 8
}]
```

In the Billing fixture, Issue raises InvoiceIssued. The PostCharge handler calls Charge, which can reach I/O either directly through an unresolved edge or through Log. The query returns a four-edge path requiring review and a five-edge observed path. A depth limit of three returns no match and sets `truncated` to true.

The algorithm runs breadth-first over the vertex, token position and review flag. A repeated step can stay on its token or advance. Visiting each state once terminates cycles. Canonical edge order breaks ties. The response keeps one shortest witness per endpoint and review class with original edge directions and locations. Reverse traversal changes the search direction only.

Any inferred or unresolved edge sets `review` on the witness. Snapshot coverage and search truncation are independent of that flag. Check `complete` and `truncated` before interpreting an empty result. Even a complete input covers only the producer's stated projection. A graph match alone proves neither a runtime effect nor a policy violation.

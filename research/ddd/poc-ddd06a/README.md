# POC-DDD06A · Aggregate root conventions

[Roslyn adapter](Markers.cs) · [Controls](../poc-ddd01/phase1.py) · [Run the experiments](../../fcis/poc-14e/README.md#reproduce)

Without YAML the discovery executable checks concrete classes independently of the DDD06 identity pass. An implemented IAggregateRoot or an AggregateRoot base with zero or one type parameter supplies a convention. The evidence includes the concrete declaration and marker site. Marker names alone are heuristics. The output is always review-only.

The three-project fixture reports four conventional candidates including NoIdentity, Standard and two generic descendants. AlmostAggregateRoot is unmarked and remains uncertain. Ledger is inferred through its lifecycle. The real sample produced ten conventional root candidates. Giving their interface explicitly changed those ten to Declared and left the write results unchanged.

Read the new entities array for ranked suggestions and rootStatus. The aggregates array retains the original identity-based view for comparison. Status precedence is Conflict, Declared, Candidate, Inferred and Uncertain. This stage uses the existing limited DDD06 ownership evidence. Full graph and behavioral conflict validation remain DDD06D and DDD06E.

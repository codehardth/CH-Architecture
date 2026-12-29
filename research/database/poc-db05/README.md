# POC-DB05 · Cross-context data ownership

[Replay](../../ddd/poc-ddd03/README.md) · [Queries, grants and ownership rules](ownership.py)

Each case executes SQL in a fresh SQLite database shared by logical contexts. A connection authorizer simulates effective reader and writer grants independently of declared ownership. It records base tables even behind a view. A second connection checks committed state. A denied update is an attempted access with no committed change. A successful update can still violate the owner policy.

Graph queries resolve Reads or Writes, reverse OwnsData and reachability through SharesWith. A shortest witness can omit parallel grants, so the evaluator checks all confirmed SharesWith edges in the trial for the exact owner, consumer, table and operation. Sharing one read permits neither a write nor another table of the same owner. Missing ownership stays unknown. Two cases also run under [DDD02](../../ddd/poc-ddd02/README.md).

This exercise covers selected SQLite statements. Native server roles, row policies, nonrelational collections, dynamic SQL and credential discovery remain untested.

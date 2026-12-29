# POC-DDD14 · Anemic domain model detection

[Handlers](Handlers.cs) · [Comparison](behavior.py) · [Run Phase 5](../poc-ddd10/README.md#run-phase-5)

Following [14M](../../fcis/poc-14m/README.md), call each handler twice with the amount fixed and invert only the domain approval. The original answer comes from DDD08 and DDD13. Instrumented reads of that answer connect the handler to its owner via `Calls <Contains`. Reading a decision on some inputs does not prove the handler respects every decision.

- Both forwarding controls followed all seven inversions.
- A duplicate rule matched every ordinary answer yet ignored all seven inversions.
- A one-branch override ignored the inversion at 100,000. A changed threshold also disagreed with the ordinary domain answer at that boundary.
- Intentional CRUD, read model and transaction script controls carry explicit roles. None of these three produced a review.

All three planted command-side problems reached review. There were zero false alarms among the five allowed fixtures. A review suggests inspecting who owns the decision. This sample does not establish that a model is anemic from property counts or automatically exempt production code by name.

# From domain evidence to a policy decision

[ไทย](discovery.th.md) · [Discovery reference](discovery.md) · [Reproducible example](examples.md)

A team reviewing a Domain project has three separate decisions. Identify the type, decide which writes qualify for review, then decide which existing findings to record.

```mermaid
flowchart TD
    A["Discover types"] --> B{"Evidence sufficient?"}
    B -->|No| C["Review owners and scope"]
    B -->|Yes| D["Preview with adopt"]
    D --> E{"Approve selection?"}
    E -->|No| F["Keep current policy"]
    E -->|Yes| G["Apply with discover"]
    G --> H["Run check"]
    F --> H
    H --> I["Review baseline separately"]
```

## Review a candidate

1. Start with `scope.analyzed` and `scope.notAnalyzed`. When a repository lives in another project, a missing contract here leaves a question open. Check the actual persistence boundary with the domain owner.
2. Check `classification` and `rootStatus` separately. A technical marker can identify an audit record as a candidate. A score of three only puts a type on the review list. Read `review` and the locations in `evidence`.
3. For a proposed child, trace creation and insertion. Ask whether another root can keep the same instance or a repository can save it independently. Inspect unresolved edges and conflicts before selection. A proposed edge grants no permission to mutate a list.

## Predict the effect

On an initialized project, use `adopt --entity` with the exact concrete type that contains the method. Repeat the flag for more types. Compare [impact fields](adoption.md) on the same scan.

| Observed operation | Expected effect with Pragmatic and `unresolved: review` |
|---|---|
| Eligible direct assignment to the selected type's own field | Review as FC012M |
| Eligible assignment to an inherited automatic property in the same project | Review as FC012M |
| Write through another object or a custom setter without verified storage | Still blocked |
| Change a stored collection through a mutator already flagged as FC012 | Still blocked |
| Read the system clock in the same expression | Independently blocked |

A base class entry does not cover its derived classes. Check [all write categories](diagnostics.md#writes), including operators that can have external effects. If selection changes nothing, leave it out.

## Record the decision

Inspect the proposed YAML and its full diff. If approved, run the exact command from `nextSteps`. A stale digest requires a fresh preview. Review the Git diff, rerun `check` and test the aggregate's invariants. For a new baseline, use [adopt's separate baseline approval](adoption.md). For an existing one, inspect [changes after an upgrade](baseline.md#preview-2).

Cross-project context maps and enforcement of reviewed aggregate boundaries remain [research and planned work](capability-matrix.md).

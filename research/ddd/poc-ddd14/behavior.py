"""Graph the observed reads separately from the behavioral comparison."""
from study import Trial, check


def graph(row):
    t = Trial("DDD14/" + row["name"])
    t.role = row["role"]
    t.samples = row["samples"]
    check([x["amount"] for x in t.samples] == [-1, 0, 1, 50, 99999, 100000, 100001], "missing trial")
    check([x["approved"] for x in t.samples] == [False, False, True, True, True, True, False], "oracle")
    t.edge("AggregateRoot:Invoice", "Contains", "Method:EditDecision", "Phase 4 amount rule", "Confirmed")
    for sample in t.samples:
        if sample["read"]:
            t.edge("Handler:" + row["name"], "Calls", "Method:EditDecision",
                   "read decision at " + str(sample["amount"]))
    t.ask("authority", "Handler:" + row["name"], "Calls <Contains")
    return t


def assess(t):
    ignored = [x["amount"] for x in t.samples if x["normal"] == x["flipped"]]
    drift = [x["amount"] for x in t.samples if x["normal"] != x["approved"]]
    authority = t.ends("authority") == {"Invoice"}
    t.state = dict(role=t.role, authority=authority, ignored=ignored, drift=drift)
    if t.role in ("crud", "read-model", "transaction-script"):
        return "exempt"
    if t.role != "command":
        return "review-role"
    if not authority:
        return "review-duplicate" if ignored else "review-unresolved"
    return "review-override" if ignored or drift else "forward"

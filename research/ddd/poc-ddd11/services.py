"""Classify a bounded service sample by the methods and effects it can reach."""
from study import Trial, check

UNCERTAIN = {"recursive", "opaque", "mutable-capture", "mutable-field"}


def graph(row):
    name = row["entry"].split("(")[0].split(".")[-1]
    t = Trial("DDD11/" + name)
    t.state = {"scope": row["scope"], "probe": row["verdict"]}
    start = "Method:" + name
    for item in row["evidence"]:
        caller = start
        effect = item["effect"]
        for i, step in enumerate(item["path"][1:], start=1):
            member = step["member"]
            if member == "definition":
                break
            site = ("poc-ddd11/Services.cs", f"L{step['line']}:{step['column']}")
            if effect in UNCERTAIN and i == len(item["path"]) - 1:
                # A recursive trace ends on a method site, even for a self-call.
                t.edge(caller, "HasEffect", "Effect:" + effect, member, "Unresolved", site)
            elif member.startswith("BillingStudy.Services.") or member == "delegate.Invoke":
                target = "Method:" + member.split("(")[0].split(".")[-1]
                # The callback argument and invoke site can name the very same method.
                if target != caller:
                    t.edge(caller, "Calls", target, member, site=site)
                caller = target
            else:
                check(effect == "io", "unsupported terminal operation")
                t.edge(caller, "HasEffect", "Effect:io", member, site=site)
    t.ask("direct", start, "Calls")
    t.ask("targets", start, "Calls+")
    t.ask("effects", start, "Calls+ HasEffect")
    t.ask("local", start, "HasEffect")
    return t


def assess(t):
    direct, targets = t.ends("direct"), t.ends("targets")
    effects = t.ends("effects") | t.ends("local")
    if t.state["probe"] == "review" or t.review("effects") or t.review("local") or effects & UNCERTAIN:
        return "review-unresolved"
    if "io" in effects:
        if "Price" in direct:
            return "review-hidden-io" if "Invoke" in targets else "review-mixed"
        if {"Calculate", "Persist"} <= direct and t.state["scope"] == "shell":
            return "orchestration"
        if "Store" in direct and "Price" not in targets:
            return "persistence"
        return "review-mixed"
    return "calculation" if "Price" in targets else "review-unresolved"

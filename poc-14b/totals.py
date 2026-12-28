"""Compare two completed CLI JSON reports locally. Output counts only."""
from collections import Counter
import json
from pathlib import Path
import sys


def totals(strict, pragmatic):
    for report in (strict, pragmatic):
        if (report.get("schema") != "ch.architecture/1" or
                report.get("covered") != ["FC012", "FC012U"] or
                report.get("status") not in ("pass", "block", "review")):
            raise ValueError("Expected two completed checks")
        if "summary" in report:
            raise ValueError("A summarized report lists one entry per file and rule, so locations cannot be compared")
    if ("purity" in strict or pragmatic.get("purity", {}).get("profile") != "pragmatic" or
            strict["project"] != pragmatic["project"] or
            strict.get("generated") != pragmatic.get("generated")):
        raise ValueError("Check profile order, project and generator evidence")

    def original(d):
        code = "FC012" if d["id"] == "FC012M" else d["id"]
        return d["file"], d["line"], d["column"], code

    before, after = strict["diagnostics"], pragmatic["diagnostics"]
    if (any(d["id"] == "FC012M" for d in before) or
            Counter(map(original, before)) != Counter(map(original, after))):
        raise ValueError("Inconsistent findings or locations")
    return {name: dict(Counter(d["id"] for d in report["diagnostics"]), status=report["status"])
            for name, report in (("strict", strict), ("pragmatic", pragmatic))}


if __name__ == "__main__":
    if len(sys.argv) != 3:
        sys.exit("Usage: python3 totals.py strict.json pragmatic.json")
    print(json.dumps(totals(*(json.loads(Path(p).read_text()) for p in sys.argv[1:])), indent=2))

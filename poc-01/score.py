import csv, json, sys, os, yaml, statistics as st
from pathlib import Path

os.chdir(Path(__file__).resolve().parent)


def load(file):
    return json.loads(Path(file).read_text())


spec = yaml.safe_load(Path("architecture.yaml").read_text())
p = spec["policy"]
if (
    spec["version"] != 1
    or spec["scope"] != "FunctionalCore"
    or set(p)
    != set(
        "error warning info unresolved_action explicit_unknown max_silent_misses max_pure_blocks require_opaque_review".split()
    )
):
    raise ValueError("Unsupported policy schema")
for a in ("error", "warning", "info", "unresolved_action"):
    if p[a] not in ("review", "block"):
        raise ValueError(a)
for a in ("max_silent_misses", "max_pure_blocks"):
    if type(p[a]) != int or p[a] < 0:
        raise ValueError(a)
if type(p["require_opaque_review"]) != bool or type(p["explicit_unknown"]) != list:
    raise ValueError("Bad gate")
cases = load("cases.json")
raw = load("results/diagnostics.json")
labels = {"Y": "PurityAnalyzer", "R": "Purity.Analyzer", "CH": "CH.Architecture"}
assert set(raw) == set(labels) and all(set(x) == set(cases) for x in raw.values())


def action(diags, strict=False):
    statuses = [
        p["unresolved_action"] if d["id"] in p["explicit_unknown"] else p[d["severity"]]
        for d in diags
    ]
    return (
        "block"
        if "block" in statuses or (strict and statuses)
        else ("review" if statuses else "silent")
    )


summary = {}
for t, diags in raw.items():
    summary[t] = {}
    for cohort in ["main", "original", "extra", "unmarked", "all"]:
        subset = {
            k: v
            for k, v in cases.items()
            if cohort == "all"
            or (v["suite"] != "unmarked" if cohort == "main" else v["suite"] == cohort)
        }
        table = {
            truth: {
                a: sum(
                    action(diags[k]) == a
                    for k, v in subset.items()
                    if v["truth"] == truth
                )
                for a in ["block", "review", "silent"]
            }
            for truth in ("effect", "pure", "opaque", "policy")
        }
        ok = (
            table["effect"]["silent"] <= p["max_silent_misses"]
            and table["pure"]["block"] <= p["max_pure_blocks"]
            and (not p["require_opaque_review"] or not table["opaque"]["silent"])
        )
        summary[t][cohort] = dict(
            table=table,
            gate="PASS" if ok else "FAIL",
            n=len(subset),
            unknown_only=sum(
                bool(diags[k])
                and all(i["id"] in p["explicit_unknown"] for i in diags[k])
                for k in subset
            ),
        )
    print(t, summary[t]["main"], summary[t]["extra"]["table"])
with open("results/matrix.csv", "w", newline="", encoding="utf-8-sig") as f:
    w = csv.writer(f)
    w.writerow(
        ["case", "suite", "truth"]
        + [labels[t] + s for t in labels for s in (" status", " ids")]
    )
    for k, v in cases.items():
        w.writerow(
            [k, v["suite"], v["truth"]]
            + [
                i
                for t in labels
                for i in (
                    action(raw[t][k]),
                    ",".join(sorted(set(d["id"] for d in raw[t][k]))),
                )
            ]
        )
Path("results/summary.json").write_text(json.dumps(summary, indent=2))
times = []
if Path("results/timing.json").exists():
    rows = load("results/timing.json")[1:]
    if len(rows) == 8:
        for t in ["base", *labels]:
            v = [r[t] for r in rows]
            m = st.median(v)
            if t == "base":
                base = m
            times.append(
                [
                    labels.get(t, "Baseline"),
                    round(m, 1),
                    round(min(v)),
                    round(max(v)),
                    round((m / base - 1) * 100, 1),
                ]
            )
        print(times)
payload = dict(
    labels=labels,
    cases=cases,
    raw=raw,
    states={t: {k: action(d) for k, d in ds.items()} for t, ds in raw.items()},
    times=times,
    summary=summary,
    policy=spec,
)
if Path("dashboard.tpl").exists():
    Path("results/CH-Purity-Report.html").write_text(
        Path("dashboard.tpl")
        .read_text()
        .replace(
            "/*PAYLOAD*/", json.dumps(payload, ensure_ascii=False).replace("</", "<\\/")
        )
    )
if "--gate" in sys.argv:
    t = sys.argv[sys.argv.index("--gate") + 1]
    sys.exit(0 if summary[t]["main"]["gate"] == "PASS" else 1)

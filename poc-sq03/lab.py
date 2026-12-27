"""Run only against a dedicated local Community Build instance."""

import json, os, re, shutil, subprocess, sys, tempfile, time
from pathlib import Path
from urllib.parse import urlencode, urlsplit
from urllib.request import Request, urlopen

HERE = Path(__file__).resolve().parent
SQ02 = HERE.parent / "poc-sq02"
sys.path.insert(0, str(SQ02))
from compare import current, measure, normalize
from export import SOURCE


def api(endpoint, post=False, **params):
    url = os.environ["SONAR_HOST_URL"].rstrip("/") + "/api/" + endpoint
    encoded = urlencode(params)
    req = Request(
        url if post else url + "?" + encoded,
        data=encoded.encode() if post else None,
        headers={"Authorization": "Bearer " + os.environ["SONAR_TOKEN"]},
    )
    with urlopen(req, timeout=20) as res:
        return json.loads(res.read() or b"{}")


def require(ok, message):
    if not ok:
        raise ValueError(message)


def readback(stage, key, report):
    (task_file,) = (stage / "Demo").rglob("report-task.txt")
    props = dict(
        x.split("=", 1) for x in task_file.read_text().splitlines() if "=" in x
    )
    require(props["projectKey"] == key, "wrong task")
    deadline = time.monotonic() + 150
    while time.monotonic() < deadline:
        task = api("ce/task", id=props["ceTaskId"])["task"]
        if task["status"] == "SUCCESS":
            break
        require(task["status"] in ("PENDING", "IN_PROGRESS"), task["status"])
        time.sleep(1)
    else:
        raise TimeoutError("analysis timeout")
    require(task["componentKey"] == key, "wrong project")
    aid = task["analysisId"]

    def latest():
        require(
            api("project_analyses/search", project=key, ps=1)["analyses"][0]["key"]
            == aid,
            "analysis superseded",
        )

    latest()
    result = api("qualitygates/project_status", analysisId=aid)["projectStatus"]
    files = {
        x["key"]: x["path"]
        for x in api("components/tree", component=key, qualifiers="FIL", ps=500)[
            "components"
        ]
    }
    issues = api(
        "issues/search",
        components=key,
        resolved="false",
        additionalFields="_all",
        ps=500,
    )
    require(len(issues["issues"]) == issues["paging"]["total"], "truncated issues")
    external = [
        x for x in issues["issues"] if x["rule"].startswith("external_ch-architecture:")
    ]
    version = api("system/status")["version"]
    read = measure(report, normalize(files, external, version))
    require(read["complete"], "incomplete import")
    metrics = {
        x["metric"]: int(x["value"])
        for x in api("measures/component", component=key, metricKeys="violations")[
            "component"
        ]["measures"]
    }
    latest()
    return dict(
        server=version,
        gate=result["status"],
        conditions=sorted(result["conditions"], key=lambda c: c["metricKey"]),
        violations=metrics["violations"],
        nonCH=len(issues["issues"]) - len(external),
        **read
    )


def scan(prefix, case, variant, gate=None, repeat=False):
    key = prefix + "-" + case
    report = current()
    if variant == "none":
        report["issues"] = []
    if variant == "review":
        report["issues"] = [i for i in report["issues"] if i["ruleId"] == "FC012U"]
    work = HERE / ".work"
    work.mkdir(exist_ok=True)
    stage = Path(tempfile.mkdtemp(dir=work, prefix=case + "-"))
    demo = stage / "Demo"
    demo.mkdir()
    for source in [
        SOURCE / "Demo/Directory.Build.props",
        *(SOURCE / "Demo").glob("*/*.cs"),
    ]:
        dest = demo / source.relative_to(SOURCE / "Demo")
        dest.parent.mkdir(exist_ok=True)
        shutil.copyfile(source, dest)
    (demo / "Combined.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk" />\n')
    if variant != "none":
        (stage / "report.json").write_text(json.dumps(report, ensure_ascii=False))
    if not repeat:
        api("projects/create", True, project=key, name=key, mainBranch="main")
    else:
        case = "rescan-full"
    if gate:
        api("qualitygates/select", True, projectKey=key, gateName=gate)
    active = api("qualitygates/get_by_project", project=key)["qualityGate"]["name"]
    require(active == (gate or "Sonar way"), "unexpected quality gate " + active)
    with (stage / "scanner.log").open("w") as log:
        subprocess.run(
            ["bash", HERE / "scan.sh", stage],
            env=dict(os.environ, SQ_KEY=key),
            stdout=log,
            stderr=subprocess.STDOUT,
            timeout=180,
            check=True,
        )
    row = dict(
        case=case,
        policy="overall" if gate else "Sonar way",
        variant=variant,
        **readback(stage, key, report)
    )
    (work / (prefix + "-" + case + ".json")).write_text(
        json.dumps(row, indent=2) + "\n"
    )
    print(case, row["gate"], row["violations"], row["primary"], flush=True)
    return row


def setup(prefix):
    require(
        urlsplit(os.environ["SONAR_HOST_URL"]).hostname
        in ("localhost", "127.0.0.1", "::1"),
        "use local lab",
    )
    require(
        re.fullmatch(r"[a-z][a-z0-9-]{2,40}", prefix),
        "choose a new short lowercase prefix",
    )


def controls(prefix, threshold):
    gate = prefix + "-overall"
    api("qualitygates/create", True, name=gate)
    api(
        "qualitygates/create_condition",
        True,
        gateName=gate,
        metric="violations",
        op="GT",
        error=threshold,
    )
    return [scan(prefix, "overall-" + v, v, gate) for v in ("none", "review", "full")]


def main(prefix):
    setup(prefix)
    baseline = scan(prefix, "baseline", "none")
    rows = [
        baseline,
        scan(prefix, "default-full", "full"),
        *controls(prefix, baseline["violations"]),
    ]
    rows.append(scan(prefix, "baseline", "full", repeat=True))
    (HERE / ".work" / (prefix + "-results.json")).write_text(
        json.dumps(rows, indent=2) + "\n"
    )


if __name__ == "__main__":
    main(sys.argv[1])

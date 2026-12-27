import json
import os
import sys
from pathlib import Path
import time
from urllib.parse import urlencode
from urllib.request import Request, urlopen

key = os.environ["SQ_KEY"]


def require(ok, reason):
    if not ok:
        raise ValueError(reason)


def get(endpoint, **params):
    url = (
        os.environ["SONAR_HOST_URL"].rstrip("/")
        + "/api/"
        + endpoint
        + "?"
        + urlencode(params)
    )
    req = Request(url, headers={"Authorization": "Bearer " + os.environ["SONAR_TOKEN"]})
    with urlopen(req, timeout=45) as res:
        return json.load(res)


def pages(endpoint, field, **params):
    values = []
    for page in range(1, 21):
        batch = get(endpoint, **params, p=page, ps=500)
        values.extend(batch[field])
        if len(values) == batch["paging"]["total"]:
            return values
        if not batch[field]:
            break
    raise ValueError("Incomplete pages")


def collect():
    (task_file,) = (Path(sys.argv[1]) / "Demo").rglob("report-task.txt")
    props = dict(
        line.split("=", 1) for line in task_file.read_text().splitlines() if "=" in line
    )
    require(props["projectKey"] == key, "Project mismatch")
    for _ in range(120):
        task = get("ce/task", id=props["ceTaskId"])["task"]
        if task["status"] == "SUCCESS":
            break
        if task["status"] not in ("PENDING", "IN_PROGRESS"):
            raise ValueError(task["status"])
        time.sleep(2)
    else:
        raise TimeoutError("Analysis incomplete")
    require(task["componentKey"] == key, "Task mismatch")

    def latest():
        require(
            get("project_analyses/search", project=key, ps=1)["analyses"][0]["key"]
            == task["analysisId"],
            "Analysis superseded",
        )

    latest()
    files = {
        c["key"]: c["path"]
        for c in pages("components/tree", "components", component=key, qualifiers="FIL")
    }
    issues = []
    for x in pages(
        "issues/search",
        "issues",
        components=key,
        resolved="false",
        additionalFields="_all",
    ):
        if x["rule"].startswith("external_ch-architecture:"):
            issues.append(x)
    latest()
    return files, issues


if __name__ == "__main__":
    from compare import normalize

    files, issues = collect()
    version = get("system/status")["version"]
    print(json.dumps(normalize(files, issues, version), indent=2, ensure_ascii=False))

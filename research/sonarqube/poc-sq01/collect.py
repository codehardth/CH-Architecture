"""Collect a completed native analysis from an isolated Community Build project."""

import json
import os
from pathlib import Path
import time
from urllib.parse import urlencode
from urllib.request import Request, urlopen

ROOT = Path(__file__).resolve().parent
WORK = ROOT / ".work"
key = os.environ["SQ_KEY"]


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
    (task_file,) = (WORK / "src").rglob("report-task.txt")
    props = dict(
        line.split("=", 1) for line in task_file.read_text().splitlines() if "=" in line
    )
    assert props["projectKey"] == key
    for _ in range(120):
        task = get("ce/task", id=props["ceTaskId"])["task"]
        if task["status"] == "SUCCESS":
            break
        if task["status"] not in ("PENDING", "IN_PROGRESS"):
            raise ValueError(task["status"])
        time.sleep(2)
    else:
        raise TimeoutError("Analysis incomplete")
    assert task["componentKey"] == key

    def latest():
        assert (
            get("project_analyses/search", project=key, ps=1)["analyses"][0]["key"]
            == task["analysisId"]
        )

    latest()
    files = {
        c["key"]: c["path"]
        for c in pages("components/tree", "components", component=key, qualifiers="FIL")
    }
    issues = []
    for item in pages("issues/search", "issues", components=key, resolved="false"):
        assert item["rule"].startswith(
            ("csharpsquid:", "typescript:", "external_roslyn:CS")
        )
        issues.append(
            [
                files.get(item["component"], "(project)"),
                item.get("line", 0),
                item["rule"],
                item["message"],
            ]
        )
    profiles = {
        p["language"]: [p["name"], p["activeRuleCount"]]
        for p in get("qualityprofiles/search", project=key)["profiles"]
        if p["language"] in ("cs", "ts")
    }
    assert all(profiles[x][0] == "Sonar way" for x in ("cs", "ts"))
    latest()
    result = dict(
        server=props["serverVersion"],
        profiles=profiles,
        files=sorted(files.values()),
        issues=sorted(issues),
    )
    (WORK / "native.json").write_text(json.dumps(result, indent=2) + "\n")
    print(result["server"], profiles, len(files), len(issues))


if __name__ == "__main__":
    collect()

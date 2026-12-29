"""Scan the same code seven ways on a disposable local SonarQube and save what it kept."""

import json
import os
from pathlib import Path
import re
import subprocess
import sys
import tempfile
import time
from concurrent.futures import ThreadPoolExecutor
from urllib.parse import urlencode, urlsplit
from urllib.request import ProxyHandler, Request, build_opener

from stage import fingerprint, stage

HERE = Path(__file__).resolve().parent
PROFILES = ("Sonar way core", "Sonar way comprehensive", "all rules")
# Name -> (quality profile, analyzer package in the build, its findings lowered to information, SARIF imported)
VARIANTS = {
    "default": (PROFILES[0], False, False, False),
    "comprehensive": (PROFILES[1], False, False, False),
    "all": (PROFILES[2], False, False, False),
    "package": (PROFILES[2], True, False, False),
    "advisory": (PROFILES[2], True, True, False),
    "report": (PROFILES[2], False, False, True),
    "twice": (PROFILES[2], True, True, True),
}
OPENER = build_opener(ProxyHandler({}))


def api(endpoint, post=False, **params):
    url = f"{os.environ['SONAR_HOST_URL'].rstrip('/')}/api/{endpoint}"
    data = urlencode(params)
    request = Request(url if post else f"{url}?{data}", data=data.encode() if post else None,
                      headers={"Authorization": "Bearer " + os.environ["SONAR_TOKEN"]})
    with OPENER.open(request, timeout=60) as response:
        return json.loads(response.read() or b"{}")


def run(folder, *command, check=True):
    done = subprocess.run(command, cwd=folder, capture_output=True, text=True, timeout=240)
    if check and done.returncode:
        raise RuntimeError(f"{command[:2]} failed\n{done.stdout[-3000:]}\n{done.stderr[-2000:]}")
    return done


def readback(folder, key):
    (task_file,) = (folder / ".sonarqube").rglob("report-task.txt")
    task_id = dict(line.split("=", 1) for line in task_file.read_text().splitlines())["ceTaskId"]
    for _ in range(90):
        task = api("ce/task", id=task_id)["task"]
        if task["status"] == "SUCCESS":
            break
        if task["status"] not in ("PENDING", "IN_PROGRESS"):
            raise RuntimeError(task["status"])
        time.sleep(1)
    else:
        raise TimeoutError("The analysis did not finish")
    files = [c["path"] for c in api("components/tree", component=key, qualifiers="FIL", ps=500)["components"]]
    issues = []
    for page in range(1, 11):
        batch = api("issues/search", components=key, resolved="false", ps=500, p=page)
        issues += batch["issues"]
        if len(issues) == batch["paging"]["total"]:
            break
    else:
        raise RuntimeError("Too many issues")
    gate = api("qualitygates/project_status", projectKey=key)["projectStatus"]["status"]
    return dict(
        gate=gate,
        files=sorted(files),
        issues=sorted(
            # An issue on the project itself has no file.
            [i["component"].partition(":")[2], i.get("line", 0), i["rule"], i["message"]] for i in issues
        ),
    )


def use_feed(folder, feed):
    (Path(folder) / "nuget.config").write_text(
        f'<configuration><packageSources><add key="ch" value="{feed}" /></packageSources></configuration>'
    )


def check(feed, tool):
    """Run ch-arch itself. Its SARIF is the reference for what an import should keep."""
    with tempfile.TemporaryDirectory() as folder:
        stage(folder, True)
        use_feed(folder, feed)
        run(folder, "dotnet", "restore", "Core")
        done = run(folder, tool, "check", "--format", "sarif", check=False)
        if done.returncode != 1:
            raise RuntimeError(done.stdout[-2000:] + done.stderr[-2000:])
        return done.stdout


def scan(prefix, name, feed, scanner, sarif):
    profile, installed, advisory, imported = VARIANTS[name]
    key = f"{prefix}-{name}"
    api("projects/create", True, project=key, name=key)
    api("qualityprofiles/add_project", True, project=key, language="cs",
        qualityProfile=f"{prefix} all rules" if profile == "all rules" else profile)
    with tempfile.TemporaryDirectory() as temporary:
        folder = Path(temporary)
        stage(folder, installed)
        use_feed(folder, feed)
        options = []
        if imported:
            (folder / "ch.sarif").write_text(sarif)
            options = [f"/d:sonar.sarifReportPaths={folder}/ch.sarif"]
        run(folder, scanner, "begin", f"/k:{key}", f"/d:sonar.host.url={os.environ['SONAR_HOST_URL']}",
            f"/d:sonar.token={os.environ['SONAR_TOKEN']}", "/d:sonar.scm.disabled=true",
            f"/d:sonar.projectBaseDir={folder}", "/d:sonar.scanner.skipJreProvisioning=true",
            "/d:sonar.scanner.scanAll=false", *options)
        built = run(folder, "dotnet", "build", "Core", "--no-incremental",
                    *(["-p:ChArchAdvisory=true"] if advisory else []), check=False)
        ended = run(folder, scanner, "end", f"/d:sonar.token={os.environ['SONAR_TOKEN']}", check=False)
        result = dict(profile=profile, build="failed" if built.returncode else "succeeded")
        if ended.returncode:
            if "No analyzable projects were found" not in ended.stdout + ended.stderr:
                raise RuntimeError(ended.stdout[-3000:] + ended.stderr[-3000:])
            result.update(analysis="none", gate="none", files=[], issues=[])
        else:
            result.update(analysis="uploaded", **readback(folder, key))
    print(name, result["build"], result["analysis"], result["gate"], len(result["files"]), len(result["issues"]), flush=True)
    return result


def main():
    prefix, feed, tool, scanner = sys.argv[1:]
    if urlsplit(os.environ["SONAR_HOST_URL"]).hostname != "127.0.0.1" or not re.fullmatch(r"[a-z][a-z0-9-]{2,30}", prefix):
        raise SystemExit("Use a disposable server on 127.0.0.1 and a new short prefix")
    feed = str(Path(feed).resolve())
    everything = api("qualityprofiles/create", True, name=f"{prefix} all rules", language="cs")["profile"]["key"]
    api("qualityprofiles/activate_rules", True, targetKey=everything, languages="cs", is_template="false")
    profiles = {p["name"].removeprefix(prefix + " "): p["activeRuleCount"]
                for p in api("qualityprofiles/search", language="cs")["profiles"]}
    sarif = check(feed, tool)
    with ThreadPoolExecutor(3) as pool:
        runs = dict(zip(VARIANTS, pool.map(lambda name: scan(prefix, name, feed, scanner, sarif), VARIANTS)))
    # Every issue list is large and mostly repeated, so keep one row per line.
    lines = lambda rows: "[\n" + ",\n".join(json.dumps(r, ensure_ascii=False) for r in rows) + "\n]"
    direct = sorted([r["locations"][0]["physicalLocation"]["artifactLocation"]["uri"],
                     r["locations"][0]["physicalLocation"]["region"]["startLine"], r["ruleId"], r["message"]["text"]]
                    for r in json.loads(sarif)["runs"][0]["results"])
    parts = [f'"cases": {json.dumps(fingerprint())}', f'"server": {json.dumps(api("system/status")["version"])}',
             f'"profiles": {json.dumps({p: profiles[p] for p in PROFILES})}', f'"ch": {lines(direct)}', '"runs": {']
    body = ",\n".join(
        json.dumps(name) + ": " + json.dumps({k: v for k, v in r.items() if k != "issues"})[:-1] + f', "issues": {lines(r["issues"])}}}'
        for name, r in runs.items())
    text = "{\n" + ",\n".join(parts) + "\n" + body + "\n}}\n"
    json.loads(text)
    (HERE / "results").mkdir(exist_ok=True)
    (HERE / "results/evidence.json").write_text(text)


if __name__ == "__main__":
    main()

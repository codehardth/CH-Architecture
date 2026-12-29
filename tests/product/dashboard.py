"""Aggregate packaged check and gate reports. The probe repositories are disposable fixtures."""
import json
from pathlib import Path
import shutil
import subprocess
import sys
from tempfile import TemporaryDirectory

from playwright.sync_api import sync_playwright
import accuracy
import adoption_report


def browser_test(path, expected):
    with sync_playwright() as playwright:
        chrome = shutil.which("google-chrome") or shutil.which("chromium")
        browser = playwright.chromium.launch(executable_path=chrome)
        page = browser.new_page(offline=True, viewport={"width": 360, "height": 800})
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("console", lambda msg: errors.append(msg.text) if msg.type == "error" else None)
        page.goto(path.as_uri())
        rows = page.locator("details:visible")
        assert rows.count() == 4
        page.click('.card[data-status="block"]')
        assert rows.count() == 2
        page.fill("#query", "fc012u")
        assert rows.count() == 1
        rows.locator("summary").click()
        assert "ProductProbe.cs" in rows.inner_text()
        assert "Suggested test" in rows.inner_text() and "System.DateTime.UtcNow" in rows.inner_text()
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        page.fill("#query", "no-match")
        assert page.is_visible("#empty")
        page.click("#clear")
        assert rows.count() == 4
        page.set_viewport_size({"width": 1280, "height": 900})
        page.fill("#query", "GATE003")
        assert rows.count() == 1
        with page.expect_download() as event:
            page.click("#download")
        assert json.loads(event.value.path().read_bytes()) == expected and not errors, errors
        static = browser.new_page(offline=True, java_script_enabled=False)
        static.goto(path.as_uri())
        static.locator("summary").first.click()
        assert "core-check.json" in static.locator("details").first.inner_text()
        browser.close()


def exercise(folder, tool, reports):
    def save(name, data):
        (folder / name).write_text(json.dumps(data, ensure_ascii=False), encoding="utf-8")

    def read(name):
        return json.loads((reports / name).read_bytes())

    def run(entries, code, html=False, invalid=False):
        save("team.json", dict(schema="ch.architecture.team/1", reports=entries))
        args = [tool, "dashboard", "--input", "team.json"]
        if not html:
            args += ["--format", "json"]
        proc = subprocess.run(args, cwd=folder, capture_output=True, text=True, timeout=30)
        assert proc.returncode == code, (proc.returncode, proc.stderr, proc.stdout[:250])
        if invalid:
            assert not proc.stdout and "DASH001" in proc.stderr
            return
        if html:
            assert proc.stdout.isascii() and proc.stdout.startswith("<!doctype html>")
            return proc.stdout
        doc = json.loads(proc.stdout)
        assert doc["exit"] == code and doc["schema"] == "ch.architecture.dashboard/1"
        return doc

    def source(repo, name):
        data = read(name)
        save(name, data)
        revision = data.get("gate", {}).get("head", read("comparison.json")["head"])
        return dict(repository=repo, revision=revision, file=name)

    core = source("codehardth/CH-Architecture", "core-check.json")
    graph = source(core["repository"], "solution-check.json")
    block = source("demo/core-probe", "probe-core.json")
    review = source("demo/policy-probe", "probe-policy.json")
    cycle = source("demo/solution-probe", "probe-solution.json")
    entries = [core, graph, block, review, cycle]
    team = run(entries, 1)
    assert team["reportCount"] == 5 and team["findings"] == team["added"] == 2
    assert [r["status"] for r in team["repositories"]] == ["pass", "block", "review", "block"]
    assert "findings" not in team["repositories"][1] and "added" not in team["repositories"][0]
    example = reports / "dashboard-demo.html"
    example.write_text(run(entries, 1, html=True), encoding="ascii")
    browser_test(example, team)

    assert run([core, graph], 0)["status"] == "pass"
    assert run([core, review], 3)["added"] == 0
    assert run([review, block], 1)["status"] == "block"
    combined = run([core, dict(block, repository=core["repository"], revision=core["revision"])], 2)
    assert combined["status"] == "check-failed" and len(combined["repositories"]) == 1
    # Same revision and different operations in one repository. A PR pass is not a clean full scan.
    other = dict(cycle, revision=review["revision"], repository=review["repository"])
    assert run([review, other], 1)["repositories"][0]["status"] == "block"
    gate = read(review["file"])
    gate.update(status="pass", exit=0, diagnostics=[])
    gate["gate"].update(policyChanged=False, headStatus="block", baseStatus="block")
    gate["gate"]["total"]["existing"] = 2
    save("existing.json", gate)
    assert run([dict(review, file="existing.json")], 0)["added"] == 0

    # Validate optional guidance at import. Old reports have no extension.
    probe = read(block["file"])
    clock = next(d for d in probe["diagnostics"] if d["id"] == "FC012")
    unresolved = next(d for d in probe["diagnostics"] if d["id"] == "FC012U")
    assert unresolved.pop("guidance")["category"] == "unresolved-call"
    guide = clock.pop("guidance")
    save(block["file"], probe)
    assert run([block], 1)["added"] == 2
    assert guide["operation"] == "System.DateTime.UtcNow"
    for extra in [dict(clock={}), dict(site={}), dict(guidance={}), dict(guidance=guide, id="FC012U"),
                  dict(guidance=guide, severity="warning"),
                  dict(guidance=guide, message=clock["message"].replace(guide["operation"], "System.Guid.NewGuid()")),
                  dict(guidance=dict(guide, operation="System.DateTime.Now")),
                  dict(guidance=dict(guide, member=" ")), dict(guidance=dict(guide, category="other")),
                  dict(guidance=dict(guide, operation="System.DateTimeOffset.Today"))]:
        bad = dict(probe, diagnostics=[dict(d, **extra) if d is clock else d for d in probe["diagnostics"]])
        save(block["file"], bad)
        damaged = run([block], 2)["repositories"][0]["reports"][0]["report"]
        assert damaged["diagnostics"][0]["id"] == "DASH002"
    save(block["file"], read(block["file"]))

    save("duplicate.json", read(core["file"]))
    for bad in [[], [core, core], [core, dict(core, file="duplicate.json")],
                [core, dict(graph, revision="different")], [dict(core, typo="x")]]:
        run(bad, 2, invalid=True)
    (folder / "link.json").symlink_to(folder / core["file"])
    (folder / "bad.json").write_text('{"exit":0,"exit":1}')
    for path in ["missing.json", "../core-check.json", "link.json", "bad.json", "/tmp/report.json"]:
        failed = run([block, dict(core, file=path)], 2)
        assert failed["repositories"][1]["reports"][0]["report"]["diagnostics"][0]["id"] == "DASH002"
        assert failed["added"] == 2

    clean = read(core["file"])
    for change in [dict(schema="unknown/2"), dict(schema=1), dict(exit=1), dict(covered=[]),
                   dict(operation="validate"), dict(operation="baseline"), dict(diagnostics=[None]),
                   dict(status="block", exit=1), dict(status="review", exit=3), dict(operation="gate")]:
        save("invalid.json", dict(clean, **change))
        run([dict(core, file="invalid.json")], 2)
    # PowerShell 5.1 redirects to UTF-16. Editors can add a byte order mark to the manifest.
    text = json.dumps(clean)
    team_file = folder / "team.json"
    for encoding in ["utf-16", "utf-8-sig"]:
        (folder / "windows.json").write_text(text, encoding=encoding)
        assert run([dict(core, file="windows.json")], 0)["findings"] == 0
        team_file.write_text(team_file.read_text(encoding="utf-8"), encoding=encoding)
        result = subprocess.run([tool, "dashboard", "--format", "json", "--input", "team.json"], cwd=folder,
                                capture_output=True, text=True, timeout=30)
        assert result.returncode == 0 and json.loads(result.stdout)["status"] == "pass", result.stderr
    # One damaged report must not hide the other repositories.
    (folder / "invalid.json").write_text('{"\\ud800":1,' + text[1:])
    assert run([block, dict(core, file="invalid.json")], 2)["added"] == 2
    team_file.write_text('{"\\ud800":1}')
    result = subprocess.run([tool, "dashboard", "--input", "team.json"], cwd=folder, capture_output=True, text=True, timeout=30)
    assert result.returncode == 2 and "DASH001" in result.stderr, result.stderr
    stale = run([dict(review, revision="a" * 40)], 2)
    assert review["revision"] in stale["repositories"][0]["reports"][0]["report"]["diagnostics"][0]["message"]
    (folder / "invalid.json").write_text('{"exit":1,' + text[1:])
    run([dict(core, file="invalid.json")], 2)
    del gate["gate"]["total"]["added"]
    save("invalid.json", gate)
    run([dict(review, file="invalid.json")], 2)
    failed = dict(clean, status="check-failed", exit=2, covered=[],
                  diagnostics=[dict(id="AR006", severity="error", message="No analyzer")])
    save("error.json", failed)
    error = run([dict(core, file="error.json")], 2)
    assert "findings" not in error and "AR006" in json.dumps(error)

    # Counts describe occurrences, not grouped rows. Exception evidence remains separate.
    hostile = 'ทีม </script><img src=x onerror="alert(1)">'
    grouped = dict(clean, status="block", exit=1, summary=dict(entries=1, findings=9),
                   diagnostics=[dict(id="FC012", severity="error", message=hostile, count=9)],
                   exceptions=[dict(key=dict(rule="AR004", project="Core.csproj", target="Data.csproj"),
                                    status="applied", reason=hostile, expires="2099-01-01")])
    save("grouped.json", grouped)
    items = [dict(core, file="grouped.json", repository=hostile)]
    assert run(items, 1)["findings"] == 9
    markup = run(items, 1, html=True)
    assert "<img" not in markup and markup.count("</script>") == 2 and "&lt;img" in markup
    assert "expires 2099-01-01" in markup


if __name__ == "__main__":
    feed, reports = (Path(arg).resolve() for arg in sys.argv[1:])
    with TemporaryDirectory() as tmp:
        folder = Path(tmp)
        version = json.loads((feed / "manifest.json").read_bytes())["version"]
        subprocess.run(["dotnet", "tool", "install", "--tool-path", "tools", "CH.Architecture",
                        "--version", version, "--source", feed], cwd=folder, timeout=120, check=True)
        exercise(folder, folder / "tools/ch-arch", reports)
        accuracy.exercise(folder, folder / "tools/ch-arch", reports)
        adoption_report.exercise(folder, folder / "tools/ch-arch", reports, feed)
    print("Team dashboard verified with installed CLI, product reports, failure cases and offline Chrome")

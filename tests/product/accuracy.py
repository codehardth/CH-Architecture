"""Exercise the standalone and combined dashboard using the installed CLI."""
import json
from pathlib import Path
import shutil
import subprocess

from playwright.sync_api import sync_playwright


def exercise(folder, tool, reports):
    sample = Path(__file__).with_suffix(".json")
    data = json.loads(sample.read_bytes())
    groups = data["accuracy"]
    controls = Path(__file__).resolve().parents[2] / "research/fcis/poc-14h/results/controls.json"
    truth = json.loads(controls.read_bytes())["profiles"]
    for group in groups[:2]:
        for run, stage in zip(group["runs"], ("original", "after14I", "after14J"), strict=True):
            c = truth[group["policy"].lower()][stage]
            assert run["labels"] == dict(reviewed=c["clean"] + c["mustBlock"] + c["review"],
                                         clean=c["clean"], requiredBlocks=c["mustBlock"], exact=c["exact"],
                                         falsePositives=c["falseAlerts"], missedViolations=c["missedBlocks"])

    def render(doc, code=0, html=False, invalid=False):
        manifest = folder / "bench.json"
        manifest.write_text(doc if isinstance(doc, str) else json.dumps(doc), encoding="utf-8")
        command = [tool, "dashboard", "--input", manifest]
        if not html:
            command.extend(["--format", "json"])
        result = subprocess.run(command, cwd=folder, capture_output=True, text=True, timeout=30)
        assert result.returncode == code, (result.stderr, result.stdout[:300])
        if invalid:
            assert "DASH001" in result.stderr and not result.stdout
            return
        return result.stdout if html else json.loads(result.stdout)

    output = render(data)
    assert output["schema"] == "ch.architecture.accuracy-report/1" and "status" not in output
    first, second, domain, *_ = output["accuracy"]
    assert first["runs"][0]["missing"] == ["unresolved", "performance"]
    assert first["runs"][2]["change"] == dict(exact=29, falsePositives=-9, missedViolations=-5)
    assert second["runs"][1]["change"]["missedViolations"] == 0
    assert domain["runs"][1]["change"] == dict(unresolved=-75, medianMs=2078, medianPeakMiB=8.3)
    assert domain["runs"][1]["missing"] == ["labels"] and "labels" not in domain["runs"][1]
    demo = reports / "accuracy-demo.html"
    demo.write_text(render(data, html=True), encoding="ascii")

    # The candidate keeps every synthetic control and closes the missed entity writes. People still decide on the pilot.
    preview = json.loads(sample.with_name("preview2.json").read_bytes())
    compared = render(preview)
    assert compared["pilot"] == preview["pilot"] and compared["pilot"]["decision"] == "undecided"
    assert [g["runs"][1]["change"] for g in compared["accuracy"]] == [
        dict(exact=0, falsePositives=0, missedViolations=0)] * 2 + [
        dict(exact=0, missedViolations=0), dict(exact=9, missedViolations=-2)]
    markup = render(preview, html=True)
    assert "Pilot decision" in markup and preview["pilot"]["reason"] in markup and "Pilot decision" not in demo.read_text()
    (reports / "accuracy-preview2.html").write_text(markup, encoding="ascii")
    for bad in (dict(decision="passed", reason="x"), dict(decision="adopt", reason=" "), dict(decision="adopt"), "adopt"):
        render(dict(preview, pilot=bad), 2, invalid=True)

    # An accuracy regression cannot override a repository verdict or hide a failed import.
    entry = dict(repository="demo/shop", revision="snapshot", file="core-check.json")
    team = dict(schema="ch.architecture.team/1", reports=[entry])
    shutil.copyfile(reports / entry["file"], folder / entry["file"])
    original = render(team)
    assert "accuracy" not in original
    team["accuracy"] = [dict(groups[0], runs=groups[0]["runs"][::-1])]
    combined = render(team)
    assert combined.pop("accuracy")[0]["runs"][-1]["change"]["missedViolations"] == 5
    assert combined == original
    mixed = folder / "combined.html"
    mixed.write_text(render(team, html=True), encoding="ascii")
    entry["file"] = "missing.json"
    assert render(team, 2)["status"] == "check-failed"

    a = groups[0]["runs"][0]
    perf = groups[2]["runs"][0]["performance"]
    other = dict(analyzer="other", performance=dict(perf, runner="different"), unresolved=0,
                 labels=dict(reviewed=1, exact=1, clean=0, requiredBlocks=0, falsePositives=0, missedViolations=0))
    def manifest(*runs):
        return dict(data, accuracy=[dict(groups[0], runs=runs)])
    hostile = 'ไม่มีข้อมูล </script><img src=x onerror=alert(1)>'
    partial = manifest(dict(a, performance=perf, unresolved=0), other, dict(analyzer="preview", unavailable=hostile))
    rows = render(partial)["accuracy"][0]["runs"]
    assert rows[1]["change"] == {"unresolved": 0} and rows[2]["change"] == {}
    assert len(rows[2]["missing"]) == 3
    page = render(partial, html=True)
    assert "<img" not in page and "&lt;img" in page and page.count("</script>") == 2
    assert "across runners" in page and "different denominators" in page
    # Underflow must not turn invalid or unrepresentable evidence into a measured zero.
    for peak in (-1e-35, 1e-35):
        bad = dict(a, performance=dict(perf, medianPeakMiB=peak))
        render(manifest(bad), 2, invalid=True)
        render(dict(team, accuracy=manifest(bad)["accuracy"]), 2, invalid=True)
    for peak in (0, 1e-28, 1.25):
        measured = dict(a, performance=dict(perf, medianPeakMiB=peak))
        assert render(manifest(measured))["accuracy"][0]["runs"][0]["performance"] == measured["performance"]

    for bad in [dict(a, analyzer=" "), dict(a, unresolved=-1), dict(a, extra=1),
                dict(a, unavailable="incomplete"), dict(analyzer="empty"),
                dict(a, performance=dict(perf, samples=0)), dict(a, performance=dict(perf, medianMs=-1)),
                dict(a, performance=dict(perf, medianPeakMiB=-1)), dict(a, performance=dict(perf, runner=" ")),
                *[dict(a, labels=dict(a["labels"], **change)) for change in [
                    dict(falsePositives=11), dict(missedViolations=14), dict(exact=39), dict(clean=-1),
                    dict(requiredBlocks=40), dict(reviewed=0), dict(requiredBlocks=2147483647, clean=2147483647)]]]:
        render(manifest(bad), 2, invalid=True)
    for invalid in [manifest(), manifest(a, a), manifest(None), dict(data, accuracy=[None]),
                    dict(data, accuracy=[groups[0]] * 2), dict(data, accuracy=[]), dict(data, accuracy=None),
                    dict(data, reports=[]), dict(team, accuracy=[]), dict(data, schema="wrong"),
                    json.dumps(data).replace('"clean": 10', '"clean": 0, "clean": 10')]:
        render(invalid, 2, invalid=True)

    with sync_playwright() as pw:
        chrome = shutil.which("google-chrome") or shutil.which("chromium")
        browser = pw.chromium.launch(executable_path=chrome)
        page = browser.new_page(offline=True, viewport={"width": 360, "height": 800})
        errors = []
        page.on("pageerror", lambda e: errors.append(str(e)))
        page.on("console", lambda msg: errors.append(msg.text) if msg.type == "error" else None)
        page.goto(demo.as_uri())
        assert page.locator(".bench:visible").count() == 5
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        page.select_option("#analyzer", label="After 14J")
        page.select_option("#profile", label="Strict")
        assert page.locator(".bench tbody tr:visible").count() == 2
        assert "c67f7f8" in page.locator(".bench:visible").inner_text()
        with page.expect_download() as download:
            page.click("#download")
        assert json.loads(download.value.path().read_bytes()) == output
        page.select_option("#fixture", value="1")
        assert page.locator(".bench-empty").is_visible()
        # Printing restores all groups and their candidate rows, even from an empty filter.
        for width in (360, 1280):
            page.set_viewport_size({"width": width, "height": 800})
            page.emulate_media(media="print")
            assert page.locator(".bench:visible").count() == 5
            assert page.locator(".bench tbody tr:visible").count() == 12
            assert page.locator(".bench tbody tr[hidden]").first.evaluate(
                "row => getComputedStyle(row).display") == ("grid" if width == 360 else "table-row")
            page.emulate_media(media="screen")
            assert page.locator(".bench-empty").is_visible() and not page.locator(".bench:visible").count()
        page.click("#bench-reset")
        assert page.locator("#bench-count").inner_text() == "12 runs"
        page.goto(mixed.as_uri())
        page.fill("#query", "absent")
        assert page.locator("#empty").is_visible() and page.locator(".bench").is_visible()
        assert not errors, errors
        static = browser.new_page(offline=True, java_script_enabled=False)
        static.goto(demo.as_uri())
        assert static.locator("tbody tr").count() == 12 and "No reviewed labels" in static.locator("body").inner_text()
        browser.close()

"""Exercise the real cyclic-reference probe report offline in the runner's Chrome."""
import json
from pathlib import Path
import sys

from playwright.sync_api import sync_playwright


def exercise(reports):
    url = (reports / "probe-solution.html").as_uri()
    expected = json.loads((reports / "probe-solution.json").read_bytes())
    with sync_playwright() as playwright:
        browser = playwright.chromium.launch(channel="chrome")
        page = browser.new_page(offline=True, viewport={"width": 360, "height": 800})
        errors = []
        page.on("pageerror", lambda error: errors.append(str(error)))
        page.on("console", lambda msg: errors.append(msg.text) if msg.type == "error" else None)
        page.goto(url)
        assert not errors, errors
        assert page.evaluate("document.documentElement.scrollWidth <= innerWidth")
        entries = page.locator("article:visible")
        assert entries.count() == 2
        page.fill("#query", "no such reference")
        assert entries.count() == 0
        page.click("#clear")
        page.select_option("#severity", "error")
        page.select_option("#rule", "AR004")
        assert entries.count() == 1 and "AR004" in entries.inner_text()
        entries.locator("a").click()
        assert "#d-" in page.url
        with page.expect_download() as event:
            page.click("#download")
        assert json.loads(event.value.path().read_bytes()) == expected
        # The browser restores the query on return. The list and the counter must match it.
        page.click("#clear")
        page.fill("#query", "AR002")
        page.goto("about:blank")
        page.go_back()
        page.wait_for_function("document.querySelector('#query').value === 'AR002'")
        assert entries.count() == 1 and page.inner_text("#matches") == "1 of 2 entries"
        page.click("#clear")
        page.set_viewport_size({"width": 1280, "height": 900})
        page.locator("#projects a").first.click()
        assert "#project-" in page.url and not errors, errors
        static = browser.new_page(offline=True, java_script_enabled=False)
        static.goto(url)
        assert static.locator("article:visible").count() == 2
        assert not static.locator("#filters").is_visible()
        browser.close()


if __name__ == "__main__":
    exercise(Path(sys.argv[1]).resolve())

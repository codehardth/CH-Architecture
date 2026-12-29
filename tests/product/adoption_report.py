"""Compare the visible adoption report with its JSON, then read it on a narrow screen."""
from html.parser import HTMLParser
import json
import shutil
import subprocess

from playwright.sync_api import sync_playwright

REPEATS = 1234
MODEL = """using System;
using System.Collections.Generic;
namespace Shop;
public interface IAggregateRoot {}
public class Line { public int Id { get; set; } public void Take() { Id = 1; } }
public class Order : IAggregateRoot {
    public int Id { get; private set; }
    public int Count { get; private set; }
    readonly List<Line> lines = new();
    public void Attach(Line line) => lines.Add(line);
    public void Twice() { Count++; Count++; }
    public int Reset() { Count = 0; return DateTime.UtcNow.Day; }
    public int Ask(Func<int> f) => f();
    public void Many() { %s }
}
""" % ("Count = 1; " * REPEATS)


class Page(HTMLParser):
    """Collect the text of each finding, finding group and entity."""
    KINDS = {"article": "rows", "div.meter": "groups", "details.evidence": "entities"}

    def __init__(self, html):
        super().__init__()
        self.found = {kind: [] for kind in self.KINDS.values()}
        self.open = []
        self.data = ""
        self.capture = False
        self.feed(html)
        assert not self.open

    def handle_starttag(self, tag, attrs):
        if tag in ("meta", "input", "br", "link"):
            return
        attrs = dict(attrs)
        kind = self.KINDS.get(tag) or self.KINDS.get(f"{tag}.{attrs.get('class')}")
        if kind:
            self.found[kind].append("")
        if tag == "script":
            self.capture = attrs.get("id") == "report-data"
        self.open.append((tag, kind))

    def handle_endtag(self, tag):
        while self.open and self.open.pop()[0] != tag:
            pass

    def handle_data(self, data):
        if self.open and self.open[-1][0] == "script":
            self.data += data if self.capture else ""
        for _, kind in self.open:
            if kind:
                self.found[kind][-1] += data


def exercise(folder, tool, reports):
    app = folder / "Report"
    app.mkdir()
    (app / "Shop.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
                                     "<TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>")
    (app / "Shop.cs").write_text(MODEL)

    def adopt(form):
        result = subprocess.run([tool, "adopt", "--project", "Shop.csproj", "--format", form], cwd=app,
                                capture_output=True, text=True, timeout=300)
        assert result.returncode == 1, (result.returncode, result.stdout[-900:], result.stderr[-500:])
        return result.stdout

    html = adopt("html")
    target = reports / "adoption-demo.html"
    target.write_text(html, encoding="ascii")
    doc = json.loads(adopt("json"))
    page = Page(html)
    assert json.loads(page.data) == doc

    # Both forms count every occurrence, including identical writes that share one entry.
    rows = {(r["key"]["subject"], r["category"]): r for r in doc["baseline"]["changes"]}
    assert rows["M:Shop.Order.Twice", "self-write"]["pending"] == 2
    assert rows["M:Shop.Order.Many", "self-write"]["pending"] == REPEATS
    # A clock read on the same line as a write stays a separate finding.
    reset = [r for (subject, _), r in rows.items() if subject == "M:Shop.Order.Reset"]
    assert sorted(r["category"] for r in reset) == ["clock-read", "self-write"] and len({r["line"] for r in reset}) == 1
    changes, groups = doc["baseline"]["changes"], doc["groups"]
    assert sum(g["count"] for g in groups) == sum(r["pending"] for r in changes) == doc["baseline"]["pending"]
    for group in groups:
        assert group["count"] == sum(r["pending"] for r in changes if (r["key"]["rule"], r["key"]["severity"], r["category"])
                                     == (group["rule"], group["severity"], group["category"])), group
    assert len(page.found["groups"]) == len(groups) and len(page.found["rows"]) == len(changes)
    for text, group in zip(page.found["groups"], groups):
        assert text == f"{group['rule']} \u00b7 {group['category']} \u00b7 {group['severity']}{group['count']}", text
    for text, row in zip(page.found["rows"], changes):
        assert text.startswith(row["key"]["rule"] + row["key"]["severity"]) and row["message"] in text, text
        assert f"{row['pending']} in initial scan \u00b7 {row['category']}" in text, text

    # A type can score high and still need a decision. Say which one.
    entities = doc["discovery"]["entities"]
    line = next(e for e in entities if e["type"] == "Shop.Line")
    assert line["score"] >= 3 and "score" in line["review"], line
    for text, entity in zip(page.found["entities"], entities, strict=True):
        assert f"Score {entity['score']}" in text and (entity["review"] or "") in text, text

    with sync_playwright() as pw:
        browser = pw.chromium.launch(executable_path=shutil.which("google-chrome") or shutil.which("chromium"))
        for width in (320, 390, 1280):
            view = browser.new_page(offline=True, viewport={"width": width, "height": 800})
            view.goto(target.as_uri())
            assert view.evaluate("document.documentElement.scrollWidth <= innerWidth"), width
            # Seven digits must stay on one line, inside the panel and clear of the label.
            assert view.evaluate("""() => [...document.querySelectorAll('.meter')].every(row => {
                const label = row.querySelector('span'), count = row.querySelector('b')
                count.textContent = '1234567'
                const l = label.getBoundingClientRect(), c = count.getBoundingClientRect(), r = row.getBoundingClientRect()
                return count.getClientRects().length === 1 && c.height < 30 && count.scrollWidth <= count.clientWidth + 1 &&
                    c.right <= r.right + 1 && l.width > 90 && (l.right <= c.left || l.bottom <= c.top)
            })"""), width
            view.close()
        browser.close()
    print("Adoption HTML and JSON parity, repeated writes and narrow counts passed", flush=True)

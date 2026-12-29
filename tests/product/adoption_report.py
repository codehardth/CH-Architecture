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
public class Tag { public int Id { get; set; } }
public class Cart { readonly List<Tag> tags = new(); public void Fill() { tags.Add(new Tag()); } }
public class Basket { readonly List<Tag> tags = new(); public void Fill() { tags.Add(new Tag()); } }
public abstract class Entity { public int Id { get; init; } }
public class Customer : Entity { }
public interface ICustomerRepository { void Add(Customer customer); }
public class Order : IAggregateRoot {
    public int Id { get; private set; }
    public int Count { get; private set; }
    readonly List<Line> lines = new();
    public void Attach(Line line) => lines.Add(line);
    public void Twice() { Count++; Count++; }
    public int Reset() { Count = 0; return DateTime.UtcNow.Day; }
    public int Ask(Func<int> f) => f();
    public Action Mixed() { Count = 2; return () => Count = 2; }
    public void Many() { %s }
}
""" % ("Count = 1; " * REPEATS)


class Page(HTMLParser):
    """Collect the text of each finding, finding group and entity."""
    KINDS = {"article": "rows", "div.meter": "groups", "details.evidence": "entities", "h3": "headings", "tr": "table", "li": "items"}

    def __init__(self, html):
        super().__init__()
        self.found = {kind: [] for kind in self.KINDS.values()}
        self.open = []
        self.data = ""
        self.meters = []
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
        if tag == "progress":
            self.meters.append((int(attrs["value"]), int(attrs["max"])))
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


def exercise(folder, tool, reports, feed):
    app = folder / "Report"
    app.mkdir()
    (app / "Shop.csproj").write_text('<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup>'
                                     "<TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>")
    (app / "Shop.cs").write_text(MODEL)
    (app / "NuGet.Config").write_text('<configuration><packageSources><clear/>'
                                      f'<add key="product" value="{feed}"/></packageSources></configuration>')

    def adopt(form, *args):
        result = subprocess.run([tool, "adopt", "--project", "Shop.csproj", "--format", form, *args], cwd=app,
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
    changes, groups = doc["baseline"]["changes"], doc["groups"]
    kinds = {r["key"]["subject"]: {c["category"]: c["count"] for c in r["categories"]} for r in changes}
    assert kinds["M:Shop.Order.Twice"] == {"self-write": 2} and kinds["M:Shop.Order.Many"] == {"self-write": REPEATS}
    # The same text reaches storage directly and later from a lambda. One entry must name both.
    assert kinds["M:Shop.Order.Mixed"] == {"self-write": 1, "own-member-write": 1}
    assert all(sum(c["count"] for c in r["categories"]) == r["pending"] for r in changes)
    # A clock read on the same line as a write stays a separate finding.
    reset = [r for r in changes if r["key"]["subject"] == "M:Shop.Order.Reset"]
    assert sorted(r["categories"][0]["category"] for r in reset) == ["clock-read", "self-write"] and len({r["line"] for r in reset}) == 1
    assert sum(g["count"] for g in groups) == sum(r["pending"] for r in changes) == doc["baseline"]["pending"]
    for group in groups:
        assert group["count"] == sum(c["count"] for r in changes for c in r["categories"]
            if (r["key"]["rule"], r["key"]["severity"], c["category"]) == (group["rule"], group["severity"], group["category"])), group
    assert page.meters == [(g["count"], doc["baseline"]["pending"]) for g in groups]
    assert len(page.found["groups"]) == len(groups) and len(page.found["rows"]) == len(changes)
    for text, group in zip(page.found["groups"], groups):
        assert text == f"{group['rule']} \u00b7 {group['category']} \u00b7 {group['severity']}{group['count']}", text
    for text, row in zip(page.found["rows"], changes):
        assert text.startswith(row["key"]["rule"] + row["key"]["severity"]) and row["message"] in text, text
        parts = row["categories"]
        label = parts[0]["category"] if len(parts) == 1 else ", ".join(f"{c['count']} {c['category']}" for c in parts)
        assert f"{row['pending']} in initial scan \u00b7 {label}" in text, text

    # A type can score high and still need a decision. Say which one.
    entities = doc["discovery"]["entities"]
    open_questions = {e["type"]: e["review"] for e in entities if e["score"] >= 3}
    assert open_questions["Shop.Customer"].startswith("It is saved on its own"), open_questions
    assert open_questions["Shop.Tag"].startswith("More than one type holds it"), open_questions
    assert "owns the elements" in open_questions["Shop.Order"] and "who owns it" in open_questions["Shop.Line"], open_questions
    for text, entity in zip(page.found["entities"], entities, strict=True):
        assert f"Score {entity['score']}" in text and (entity["review"] or "") in text, text

    # The policy preview counts the same findings as the groups. An unresolved list keeps Order out of the selection, so drop it first.
    (app / "Shop.cs").write_text(MODEL.replace("lines.Add(line)", "line.Take()").replace("readonly List<Line> lines = new();", ""))
    subprocess.run([tool, "init", "--template", "fcis", "--project", "Shop.csproj"], cwd=app, check=True, timeout=120,
                   capture_output=True)
    chosen = ("--entity", "Shop.Order")
    impact = json.loads(adopt("json", *chosen))
    preview = reports / "adoption-impact-demo.html"
    preview.write_text(adopt("html", *chosen), encoding="ascii")
    shown = Page(preview.read_text())
    assert json.loads(shown.data) == impact and "Effect on this revision" in shown.found["headings"]
    order = impact["impact"]["entities"][0]
    counts = {g["category"]: g["count"] for g in impact["groups"]}
    # Shop.Line keeps the one self-write outside the selection.
    assert counts["self-write"] - 1 == order["toReview"] == REPEATS + 4, (counts, order)
    assert {r["category"]: r["count"] for r in order["remaining"]}["own-member-write"] == counts["own-member-write"] == 1
    for left in order["remaining"]:
        assert f"Still {left['severity']} \u00b7 {left['count']} \u00d7 {left['rule']} \u00b7 {left['category']}" in shown.found["items"], left
    for name in ("Current", "Proposed"):
        verdict = impact["impact"][name.lower()]
        assert f"{name} \u00b7 {verdict['profile']}{verdict['status']}{verdict['blocking']}{verdict['review']}{verdict['unresolved']}" \
            in shown.found["table"], shown.found["table"]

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
            # A label copied from a group finds its entries.
            view.fill("#query", "FC012 \u00b7 clock-read")
            assert view.locator("article:visible").count() == 1 and view.inner_text("#matches").startswith("1 of ")
            view.goto(preview.as_uri())
            # Runners differ in their default font. The wide one must fit too.
            view.evaluate("document.body.style.fontFamily = 'DejaVu Sans, Verdana, monospace'")
            assert view.evaluate("document.documentElement.scrollWidth <= innerWidth"), width
            assert view.evaluate("""() => [...document.querySelectorAll('table th, table td')].every(cell =>
                cell.scrollWidth <= cell.clientWidth + 1 && getComputedStyle(cell).overflowWrap === 'normal')"""), width
            assert view.evaluate("""() => [...document.querySelectorAll('table')].every(table => {
                const panel = table.closest('.panel'), room = parseFloat(getComputedStyle(panel).paddingRight)
                return table.getBoundingClientRect().right <= panel.getBoundingClientRect().right - room + 1
            })"""), width
            view.close()
        browser.close()
    print("Adoption HTML and JSON parity, repeated writes and narrow counts passed", flush=True)

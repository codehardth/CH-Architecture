"""Inspect the installed tool's HTML, including the parts visible without JavaScript."""
import base64
import hashlib
from html.parser import HTMLParser
import json


class Page(HTMLParser):
    def __init__(self, html):
        super().__init__()
        self.ids = set()
        self.links = []
        self.text = []
        self.scripts = []
        self.policy = ""
        self.script = False
        # Any console code page or shell redirection must leave the page readable.
        assert html.startswith("<!doctype html>") and html.isascii()
        self.feed(html)
        self.close()
        assert len(self.scripts) == 2 and all(dest in self.ids for dest in self.links)
        digest = base64.b64encode(hashlib.sha256(self.scripts[1].encode()).digest()).decode()
        assert f"script-src 'sha256-{digest}'" in self.policy and "default-src 'none'" in self.policy
        self.doc = json.loads(self.scripts[0])
        self.visible = "".join(self.text)
        assert "Exit " + str(self.doc["exit"]) in self.visible and self.doc["status"] in self.visible
        assert len([key for key in self.ids if key.startswith("d-")]) == len(self.doc["diagnostics"])
        for i, issue in enumerate(self.doc["diagnostics"], 1):
            assert f"d-{i}" in self.links and "anchor" not in issue
            assert issue["id"] in self.visible and issue["message"] in self.visible
            if issue.get("file"):
                assert issue["file"] in self.visible
            if issue.get("selfType"):
                assert issue["selfType"] in self.visible

    def handle_starttag(self, tag, attrs):
        a = dict(attrs)
        assert "src" not in a and not any(k.startswith("on") for k in a)
        if tag == "meta" and a.get("http-equiv") == "Content-Security-Policy":
            self.policy = a["content"]
        if "id" in a:
            assert a["id"] not in self.ids
            self.ids.add(a["id"])
        if "href" in a:
            assert a["href"].startswith("#")
            self.links.append(a["href"][1:])
        if tag == "script":
            self.script = True
            self.scripts.append("")

    def handle_endtag(self, tag):
        if tag == "script":
            self.script = False

    def handle_data(self, data):
        if self.script:
            self.scripts[-1] += data
        else:
            self.text.append(data)

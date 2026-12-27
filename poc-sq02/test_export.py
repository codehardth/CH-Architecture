from collections import Counter
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import subprocess
import sys
import unittest

from export import HERE, SOURCE, translate, location

ROOT = SOURCE / "Demo"


class ExportTests(unittest.TestCase):
    def setUp(self):
        self.data = json.loads((SOURCE / "results/traces.json").read_text())
        self.default = self.data["default"]
        self.entries = self.default["entries"]

    def test_golden(self):
        report = translate(self.data, ROOT)
        self.assertEqual(report, json.loads((HERE / "results/report.json").read_text()))
        self.assertEqual(len(self.entries), 33)
        self.assertEqual(
            Counter(x["status"] for x in self.entries.values()),
            {"block": 18, "review": 7, "pass": 8},
        )
        self.assertEqual(
            Counter(x["ruleId"] for x in report["issues"]), dict(FC012=18, FC012U=11)
        )
        self.assertEqual(
            sum(len(x["secondaryLocations"]) for x in report["issues"]), 37
        )
        self.assertEqual({r["id"] for r in report["rules"]}, {"FC012", "FC012U"})

    def test_empty_findings_and_failure_are_distinct(self):
        self.default.update(entries={"array": self.entries["array"]}, status="pass")
        self.assertEqual(translate(self.data, ROOT)["issues"], [])
        self.default["status"] = "check-failed"
        with self.assertRaises(ValueError):
            translate(self.data, ROOT)
        self.default.update(entries={}, status="pass")
        with self.assertRaises(ValueError):
            translate(self.data, ROOT)

    def test_scan_report(self):
        # scan.py --json writes the run itself, without the evidence wrapper.
        self.assertEqual(translate(self.default, ROOT), translate(self.data, ROOT))
        failed = dict(status="check-failed", message="Missing entry")
        with self.assertRaisesRegex(ValueError, "Missing entry"):
            translate(failed, ROOT)

    def test_trace(self):
        finding = self.entries["floating"]["issues"][0]
        item = next(
            i
            for i in translate(self.data, ROOT)["issues"]
            if " floating |" in i["primaryLocation"]["message"]
        )
        self.assertEqual(
            [
                x["filePath"]
                for x in [item["primaryLocation"], *item["secondaryLocations"]]
            ],
            ["Core/Orders.cs", "Pricing/Price.cs", "Rules/Tax.cs"],
        )
        self.assertEqual(item["secondaryLocations"][-1]["message"], finding["detail"])
        finding["path"].pop()
        with self.assertRaises(ValueError):
            translate(self.data, ROOT)

    def test_inconsistent_status(self):
        self.entries["dynamic"]["status"] = "pass"
        with self.assertRaises(ValueError):
            translate(self.data, ROOT)

    def test_missing_rule(self):
        self.entries["direct"]["issues"][0]["id"] = "UNKNOWN"
        with self.assertRaises(KeyError):
            translate(self.data, ROOT)

    def test_utf16_and_path(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp).resolve()
            child = root / "src"
            child.mkdir()
            (child / "a.cs").write_text("a😀z\n")
            (root / "other").write_text("other")
            (child / "link").symlink_to(root / "other")

            def at(file, col, line=1):
                return location(child, dict(file=file, column=col, line=line), "probe")[
                    "textRange"
                ]

            self.assertEqual(at("a.cs", 2)["endColumn"], 3)
            self.assertEqual(at("a.cs", 4)["startColumn"], 3)
            for args in [
                ("a.cs", 3),
                ("a.cs", 5),
                ("a.cs", 1, 2),
                ("a.cs", 0),
                ("a.cs", True),
                ("../other", 1),
                ("link", 1),
                (str(child / "a.cs"), 1),
            ]:
                with self.subTest(args=args), self.assertRaises(ValueError):
                    at(*args)

    def test_invalid_input_never_emits_partial_report(self):
        with TemporaryDirectory() as tmp:
            path = Path(tmp) / "broken.json"
            del self.entries["vendor-pure"]["issues"][0]["site"]
            path.write_text(json.dumps(self.data))
            result = subprocess.run(
                [sys.executable, HERE / "export.py", "--input", path],
                capture_output=True,
            )
            self.assertEqual(result.stdout, b"")
            self.assertEqual(result.returncode, 2)
            self.assertIn(b"check-failed", result.stderr)

"""Replay real Product reports and reject false passes without needing another build."""
from contextlib import redirect_stdout
from copy import deepcopy
import io
import json
from pathlib import Path
import subprocess
import sys
from tempfile import TemporaryDirectory
import unittest

from html_report import Page

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "eng"))
from self_check import CORE, GRAPH, INFRASTRUCTURE, changed, members, show, validate, validate_baseline


class ReportTests(unittest.TestCase):
    def read(self, name):
        return json.loads((reports / name).read_bytes())

    def pair(self, scope):
        return self.read(f"{scope}-check.json"), self.read(f"{scope}-check.sarif")

    def test_both_clean_scans(self):
        for scope in ("core", "solution"):
            doc, sarif = self.pair(scope)
            self.assertFalse(validate(scope, "check", (0, doc), (0, sarif)))
            validate_baseline(scope, (0, self.read(f"{scope}-baseline.json")))

    def test_offline_reports(self):
        for scope in ("core", "solution"):
            page = Page((reports / f"{scope}-check.html").read_text())
            self.assertEqual(page.doc, self.read(f"{scope}-check.json"))

    def test_disagreement(self):
        doc, sarif = self.pair("core")
        with self.assertRaises(ValueError):
            validate("core", "check", (0, doc), (2, sarif))
        sarif["runs"][0]["invocations"][0]["executionSuccessful"] = False
        with self.assertRaises(ValueError):
            validate("core", "check", (0, doc), (0, sarif))

    def test_matching_but_incomplete_reports(self):
        for scope, key, value in (("core", "covered", ["FC012", "AR004"]),
                                  ("core", "policy", "other.yaml"),
                                  ("solution", "projects", [])):
            with self.subTest(key=key):
                doc, sarif = self.pair(scope)
                doc[key] = sarif["runs"][0]["properties"][key] = value
                with self.assertRaises(ValueError):
                    validate(scope, "check", (0, doc), (0, sarif))

    def test_baseline_drift(self):
        for key in ("added", "existing", "resolved"):
            doc = self.read("core-baseline.json")
            doc["total"][key] = 1
            with self.assertRaises(ValueError):
                validate_baseline("core", (0, doc))

    def test_gate_provenance_and_policy(self):
        doc, sarif = self.pair("core")
        props = sarif["runs"][0]["properties"]
        ids = ("a" * 40, "b" * 40, "c" * 40)
        doc["operation"] = props["operation"] = "gate"
        gate = dict(zip(("requestedBase", "base", "head"), ids), policyChanged=False, total={"added": 0})
        doc["gate"] = props["gate"] = gate
        validate("core", "gate", (0, doc), (0, sarif), ids)
        for patch in ({"policyChanged": True}, {"head": ids[0]}, {"base": ids[0]},
                      {"requestedBase": ids[1]}, {"total": {"added": 1}}):
            with self.subTest(patch=patch):
                doc["gate"] = props["gate"] = gate | patch
                with self.assertRaises(ValueError):
                    validate("core", "gate", (0, doc), (0, sarif), ids)
        doc["gate"] = gate
        props["gate"] = deepcopy(gate)
        props["gate"]["total"]["added"] = 2
        with self.assertRaises(ValueError):
            validate("core", "gate", (0, doc), (0, sarif), ids)

    def test_only_a_policy_change_asks_for_review(self):
        doc, sarif = self.read("probe-policy.json"), self.read("probe-policy.sarif")
        ids = tuple(doc["gate"][key] for key in ("requestedBase", "base", "head"))
        self.assertTrue(validate("core", "gate", (3, doc), (3, sarif), ids))
        with self.assertRaises(ValueError):
            validate("core", "check", (3, doc), (3, sarif))
        # A looser policy can turn a new finding into a warning with the same exit code.
        doc["diagnostics"].append(dict(doc["diagnostics"][0], id="FC012U"))
        sarif["runs"][0]["results"].append(dict(sarif["runs"][0]["results"][0], ruleId="FC012U"))
        with self.assertRaisesRegex(ValueError, "FC012U"):
            validate("core", "gate", (3, doc), (3, sarif), ids)

    def test_findings_are_readable(self):
        doc = self.read("probe-core.json")
        text = self.printed(doc)
        self.assertIn("- probe error FC012 src/product/Core/ProductProbe.cs:1 Restricted API", text)
        doc["diagnostics"] = [dict(doc["diagnostics"][0], file="##[error]\n::error::x.cs")] * 25
        text = self.printed(doc)
        self.assertNotIn("##[", text)
        self.assertEqual((len(text.splitlines()), text.splitlines()[-1]), (21, "- 5 more in probe.json"))
        self.assertTrue(all(line.startswith("- ") for line in text.splitlines()))

    def printed(self, doc):
        with redirect_stdout(io.StringIO()) as output:
            show("probe", doc)
        return output.getvalue()

    def test_solution_members(self):
        self.assertEqual(sorted(members(ROOT)), sorted(GRAPH))

    def test_changed_infrastructure(self):
        with TemporaryDirectory() as folder:
            def git(*args):
                return subprocess.check_output(["git", "-c", "user.name=t", "-c", "user.email=t@example.invalid", *args],
                                               cwd=folder, text=True).strip()

            git("init", "-q")
            git("commit", "-q", "--allow-empty", "-m", "Base")
            base = git("rev-parse", "HEAD")
            expected = {"src/Directory.Build.targets", "Directory.Build.props", "global.json", "nuget.config",
                        "src/product/Directory.Build.props", "src/product/Purity/Rule.cs", "eng/ทดสอบ.py"}
            for path in expected | {CORE, "research/global.json", "src/other/file.cs"}:
                (Path(folder) / path).parent.mkdir(parents=True, exist_ok=True)
                (Path(folder) / path).touch()
            git("add", "-A")
            git("commit", "-qm", "Change")
            self.assertEqual(set(changed(folder, base, git("rev-parse", "HEAD"), INFRASTRUCTURE)), expected)


if __name__ == "__main__":
    reports = Path(sys.argv.pop(1))
    unittest.main()

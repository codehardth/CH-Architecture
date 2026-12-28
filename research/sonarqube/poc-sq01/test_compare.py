"""Guard against crediting file-level noise and silently passing missing files."""

import json
import unittest
import yaml
from compare import comparison, ROOT, WORK


class EvidenceTests(unittest.TestCase):
    def setUp(self):
        self.manifest = json.loads((WORK / "manifest.json").read_text())
        self.native = json.loads((ROOT / "results/native.json").read_text())
        self.rules = yaml.safe_load((ROOT / "rules.yaml").read_text())

    def score(self):
        return comparison(self.manifest, self.native, self.rules)

    def test_distinct_causes(self):
        table, metrics, counts = self.score()
        index = {r[0]: r for r in table}
        self.assertIn("S2223", index["01/State"][4])
        self.assertIn("S2223", index["01/GlobalRead"][5])
        self.assertEqual(index["01/GlobalRead"][4], "")
        self.assertIn("CS8509", index["03/new-case-missing"][7])
        self.assertNotIn("CS8509", index["03/new-case-missing"][4])
        self.assertEqual(sum(counts.values()), len(self.native["issues"]))
        m = metrics["total"]
        self.assertEqual(m["positive"], m["TP"] + m["FN"] + m["review+"])
        self.assertEqual(m["negative"], m["TN"] + m["FP"] + m["review-"])

    def test_missing_is_not_silent_pass(self):
        self.native["issues"] = []
        self.native["files"].remove("purity/Clock.cs")
        table, metrics, _ = self.score()
        self.assertEqual(metrics["total"]["missing"], 2)
        self.assertEqual(
            next(row for row in table if row[0] == "01/Clock")[3], "missing"
        )

    def test_reject_imports_and_unreviewed_rules(self):
        for rule in ("external_ch:FC012", "typescript:UNKNOWN"):
            self.native["issues"] = [["purity/Clock.cs", 4, rule, "new rule"]]
            with self.assertRaises(ValueError):
                self.score()

    def test_changed_source(self):
        self.manifest["01/Clock"]["hashes"] = ["changed"]
        with self.assertRaises(AssertionError):
            self.score()

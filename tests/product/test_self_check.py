"""Replay real Product reports and reject false passes without needing another build."""
from copy import deepcopy
import json
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[2] / "eng"))
from self_check import validate, validate_baseline


class ReportTests(unittest.TestCase):
    def read(self, name):
        return json.loads((reports / name).read_bytes())

    def pair(self, scope):
        return self.read(f"{scope}-check.json"), self.read(f"{scope}-check.sarif")

    def test_both_clean_scans(self):
        for scope in ("core", "solution"):
            doc, sarif = self.pair(scope)
            validate(scope, "check", (0, doc), (0, sarif))
            validate_baseline(scope, (0, self.read(f"{scope}-baseline.json")))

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


if __name__ == "__main__":
    reports = Path(sys.argv.pop(1))
    unittest.main()

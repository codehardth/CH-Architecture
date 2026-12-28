import json, unittest
from unittest.mock import patch
from gate import CODES, HERE, SLOTS, check, decide, decode, evaluate, parse, resolve


class GateTests(unittest.TestCase):
    def setUp(self):
        self.text = (HERE / "architecture.yaml").read_text()
        self.spec = parse(self.text)
        self.rows = [dict(check=k, status="pass") for k in SLOTS]

    def test_mandatory_slots(self):
        for name in SLOTS:
            broken = dict(self.spec)
            del broken[name]
            with self.assertRaises(ValueError):
                parse(json.dumps({"version": 1, "checks": broken}))
        with self.assertRaises(ValueError):
            parse(self.text + "version: 1\n")
        with self.assertRaises(ValueError):
            parse(self.text.replace("action: receive", "action: typo"))

    def test_paths(self):
        for bad in ("/etc/passwd", "research/fcis/poc-13/../poc-13/README.md"):
            with self.assertRaises(ValueError):
                resolve(bad)

    def test_missing_manifest(self):
        self.assertEqual(evaluate(HERE / "missing.yaml")["status"], "check-failed")

    def test_adapter_contract(self):
        for r in [
            (0, '{"status":"review"}', ""),
            (0, '{"status":"pass"}', ""),
            (1, "bad", ""),
            (-9, "", ""),
        ]:
            with self.assertRaises(ValueError):
                decode(r, {"diagnostics"})

    def test_matrix(self):
        for i, left in enumerate(("pass", "review", "block", "check-failed")):
            for j, right in enumerate(("pass", "review", "block", "check-failed")):
                self.rows[0]["status"] = left
                self.rows[-1]["status"] = right
                self.assertEqual(decide(self.rows), left if i >= j else right)
        self.assertEqual(decide(self.rows[:-1]), "check-failed")
        self.assertEqual(decide(self.rows + self.rows[:1]), "check-failed")
        self.assertEqual(
            CODES, dict(zip(["pass", "block", "check-failed", "review"], range(4)))
        )

    def test_failure_retains_other_findings(self):
        rows = [("block", {"id": "FC012"}), TimeoutError("timeout")] + [
            ("pass", {})
        ] * 5
        with patch("gate.execute", side_effect=rows):
            result = evaluate(HERE / "architecture.yaml")
        self.assertEqual(result["status"], "check-failed")
        self.assertEqual(result["results"][0]["evidence"]["id"], "FC012")
        self.assertEqual(len(result["results"]), 7)

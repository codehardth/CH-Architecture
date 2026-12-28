from pathlib import Path
import json, unittest, sys
from pr_gate import HERE, ROOT, CODES, invoke, parse, decide


class PolicyTests(unittest.TestCase):
    def setUp(self):
        self.policy, self.source, _ = parse(ROOT / "research/fcis/poc-05/architecture.yaml")
        self.scan = json.loads((ROOT / "research/fcis/poc-05/results/traces.json").read_text())[
            "default"
        ]

    def result(self, status):
        return decide(status, json.dumps(self.scan), self.policy, self.source)["status"]

    def test_status_alone_is_not_evidence(self):
        for bad in [b"", b'{"status":"pass"}', b"null", b"[]", b'{"status":"unknown"}']:
            self.assertEqual(
                decide(0, bad, self.policy, self.source)["status"], "check-failed"
            )

    def test_missing_entry(self):
        self.scan["entries"].pop("array")
        self.assertEqual(self.result(1), "check-failed")

    def test_block_with_success_exit_is_invalid(self):
        self.assertEqual(self.result(1), "block")
        self.assertEqual(self.result(0), "check-failed")

    def test_unavailable_scanner(self):
        row = invoke([HERE / ".missing-scanner"], 2, self.policy, self.source)
        self.assertEqual(row["status"], "check-failed")

    def test_crash(self):
        row = invoke(
            [sys.executable, "-c", "raise RuntimeError('crash')"],
            5,
            self.policy,
            self.source,
        )
        self.assertEqual(row["status"], "check-failed")

    def test_timeout_after_pass_output(self):
        row = invoke(
            [
                sys.executable,
                "-c",
                'import time;print("pass",flush=True);time.sleep(10)',
            ],
            0.25,
            self.policy,
            self.source,
        )
        self.assertEqual(row["reason"], "timeout")

    def test_import_does_not_override_ch(self):
        rows = json.loads((HERE / "results/main.json").read_text())
        self.assertEqual(
            [r["case"] for r in rows],
            [
                "baseline",
                "default-full",
                "overall-none",
                "overall-review",
                "overall-full",
                "rescan-full",
            ],
        )
        self.assertEqual(
            [r["gate"] for r in rows], ["OK", "OK", "OK", "ERROR", "ERROR", "OK"]
        )
        self.assertEqual([r["violations"] for r in rows], [3, 32, 3, 14, 32, 32])
        self.assertEqual([r["secondary"] for r in rows], [0, 37, 0, 1, 37, 37])
        for row in rows:
            self.assertTrue(row["complete"])
            self.assertEqual(row["nonCH"], 3)
            self.assertEqual(row["violations"], row["primary"] + 3)
            if row["policy"] == "overall":
                (condition,) = row["conditions"]
                self.assertEqual(
                    condition,
                    dict(
                        status=row["gate"],
                        metricKey="violations",
                        comparator="GT",
                        errorThreshold="3",
                        actualValue=str(row["violations"]),
                    ),
                )
        self.assertEqual(rows[-1]["conditions"][0]["metricKey"], "new_violations")
        self.assertEqual(rows[-1]["conditions"][0]["actualValue"], "0")
        self.assertEqual(self.result(1), "block")

    def test_pr_exit_codes(self):
        rows = json.loads((HERE / "results/pr.json").read_text())
        self.assertEqual(
            [r["status"] for r in rows],
            ["pass", "block", "review", "check-failed", "check-failed"],
        )
        for row in rows:
            self.assertEqual(row["exit"], CODES[row["status"]])

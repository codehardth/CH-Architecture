from unittest import TestCase
from unittest.mock import patch
from pathlib import Path
import json, sys, subprocess, tempfile
from gate import HERE, read, evaluate, storage


class SemanticTests(TestCase):
    def setUp(self):
        self.files = read(HERE)

    def test_sql_roundtrip(self):
        problems = []
        values = (0, 1, 100000, 9007199254740991)
        actual = storage(
            self.files["schema.sql"], values, values[-1], lambda *x: problems.append(x)
        )
        self.assertEqual(problems, [])
        self.assertEqual(actual, values)
        self.assertTrue(all(type(v) is int for v in actual))

    def test_spec_shape_and_bounds(self):
        text = self.files["architecture.yaml"]
        for change in [
            text + "unknown: true\n",
            text + "version: 1\n",
            text.replace("9007199254740991", "9007199254740992"),
            text.replace("100000", "false"),
        ]:
            with self.subTest(change=change):
                self.assertEqual(
                    evaluate({**self.files, "architecture.yaml": change})["status"],
                    "check-failed",
                )

    def test_sql_rejects_second_statement(self):
        self.files["schema.sql"] += "DROP TABLE orders;"
        self.assertEqual(evaluate(self.files)["status"], "check-failed")

    def test_missing_input_cli(self):
        with tempfile.TemporaryDirectory() as tmp:
            p = subprocess.run(
                [sys.executable, HERE / "gate.py", "--root", tmp], capture_output=True
            )
            self.assertEqual(p.returncode, 2)
            self.assertEqual(json.loads(p.stdout)["status"], "check-failed")

    def test_failed_tool_keeps_prior_violation(self):
        self.files["schema.sql"] = self.files["schema.sql"].replace("NOT NULL", "")
        with patch("gate.domain", side_effect=subprocess.TimeoutExpired("dotnet", 1)):
            result = evaluate(self.files)
        self.assertEqual(result["status"], "check-failed")
        self.assertEqual([e["rule"] for e in result["events"]], ["NULL", "INCOMPLETE"])

    def test_threshold_vectors(self):
        rows = json.loads((HERE / "results/evidence.json").read_text())["baseline"][
            "witnesses"
        ]
        observed = {r["cents"]: r["ui"] for r in rows}
        self.assertEqual(observed[100000], dict(review=False, display="$1000.00"))
        self.assertEqual(observed[100001], dict(review=True, display="$1000.01"))
        self.assertEqual(observed[9007199254740990]["display"], "$90071992547409.90")

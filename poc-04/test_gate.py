"""Fast checks for policy validation and the external verifier. No compiler needed."""

import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
import yaml
import gate
from spec import ROOT, parse, project

BASE = (ROOT / "architecture.yaml").read_text()


class PolicyTests(unittest.TestCase):
    def test_nested_duplicate(self):
        with self.assertRaises(ValueError):
            parse(
                BASE.replace(
                    "purity: enforced", "purity: enforced\n    purity: enforced"
                )
            )

    def test_invalid_contracts(self):
        for key, value in [
            ("layers.Shell.dependencies", ["Shell"]),
            ("layers.Core.project", "../Core/Core.csproj"),
            ("layers.Core.namespace", "Shop.Shell.Nested"),
            ("layers.Core.purity", "off"),
            ("expectedUses.Core", ["Shell"]),
            ("effects.entryPoint", "Shop.Shell.Program.Main"),
            ("unions.allowDiscardPattern", "false"),
            ("enforcement.unresolved", "ignore"),
        ]:
            with self.subTest(key=key), self.assertRaises(ValueError):
                data = yaml.safe_load(BASE)
                group, *trail = key.split(".")
                obj = data[group]
                for name in trail[:-1]:
                    obj = obj[name]
                obj[trail[-1]] = value
                parse(yaml.safe_dump(data))

    def test_order_independent_projection(self):
        with TemporaryDirectory() as tmp:
            reordered = yaml.safe_dump(yaml.safe_load(BASE), sort_keys=True)
            self.assertEqual(
                project(parse(BASE), Path(tmp)), project(parse(reordered), Path(tmp))
            )

    def test_no_old_evidence(self):
        with TemporaryDirectory() as tmp:
            with self.assertRaises(FileExistsError):
                gate.evaluate(ROOT / "Demo", ROOT / "architecture.yaml", Path(tmp))

    def test_report_without_receipt(self):
        # Even a complete analyzer timing table does not establish the active policy.
        fake = {
            "runs": [
                {
                    "tool": {
                        "driver": {
                            "rules": [
                                {
                                    "id": code,
                                    "properties": {"executionTimeInSeconds": "0.001"},
                                }
                                for code in gate.BASE | gate.PURITY
                            ]
                        }
                    },
                    "results": [],
                }
            ]
        }
        with TemporaryDirectory() as tmp:
            path = Path(tmp) / "report.sarif"
            path.write_text(json.dumps(fake))
            result = {"diagnostics": [], "coverage": {}, "observedUses": {}}
            gate.read_log(path, "Core", "pending", Path(tmp), result)
            self.assertEqual([d["id"] for d in result["diagnostics"]], ["AR006"])
            self.assertFalse(result["coverage"]["Core"]["policyMatched"])

    def test_missing_policy(self):
        with TemporaryDirectory() as tmp:
            result = gate.evaluate(
                ROOT / "Demo", Path(tmp) / "missing", Path(tmp) / "new"
            )
            self.assertEqual(gate.STATUS[result["status"]], 2)
            doc = json.loads((Path(tmp) / "new/report.sarif").read_text())
            self.assertEqual(doc["runs"][0]["results"][0]["ruleId"], "AR006")


if __name__ == "__main__":
    unittest.main()

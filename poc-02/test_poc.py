"""Offline checks for the committed projections, fixture identities and decisions."""

import hashlib
import json
import tempfile
import unittest
from itertools import permutations
from pathlib import Path

from build_cases import LAYERS, ROOT, compile_policy, fixture, load

RESULTS = ROOT / "results"


class PolicyTests(unittest.TestCase):
    def test_compile_all_pairs(self):
        spec = load("architecture.yaml")
        compiled = compile_policy(spec)
        for name, data in compiled.items():
            self.assertEqual((RESULTS / "policies" / name).read_text(), data)
        spec["layers"] = dict(reversed(list(spec["layers"].items())))
        self.assertEqual(compile_policy(spec), compiled)

        expected = {
            (s, t) for s, t in permutations(LAYERS, 2) if t in spec["layers"][s]
        }
        denied = set(permutations(LAYERS, 2)) - expected
        guardian = load("results/policies/architecture.guardian.yaml")
        self.assertEqual(
            {
                (l["id"], t)
                for l in guardian["layers"]
                for t in l["allowedDependencies"]
            },
            expected,
        )
        archunit = load("results/policies/archunit.json")
        self.assertEqual(
            {(s, t) for s, ts in archunit.items() for t in ts},
            {("Shop." + s, "Shop." + t) for s, t in denied},
        )
        linter = load("results/policies/linter.yml")["contracts"]
        for kind, prefix in [("strict", ""), ("strict_assembly_dependency", "shop.")]:
            self.assertEqual(
                {
                    (r["source"].lower(), t.lower())
                    for r in linter[kind]
                    for t in r["forbidden"]
                },
                {(prefix + s.lower(), prefix + t.lower()) for s, t in denied},
            )
        pattern = load("results/policies/pattern.json")
        edges = pattern["properties"]["relationships"]["items"]["allOf"][1][
            "properties"
        ]["relationship-type"]["enum"]
        self.assertEqual(
            {
                (e["connects"]["source"]["node"], e["connects"]["destination"]["node"])
                for e in edges
            },
            {(s.lower(), t.lower()) for s, t in expected},
        )

    def test_invalid_policy(self):
        for targets in (["Unknown"], ["Core"], ["Shell", "Shell"], "Shell"):
            spec = load("architecture.yaml")
            spec["layers"]["Core"] = targets
            with self.assertRaises(ValueError):
                compile_policy(spec)

    def test_recorded_inputs_and_outcomes(self):
        cases = load("cases.yaml")
        results = json.loads((RESULTS / "evidence.json").read_text())
        self.assertEqual(list(cases), list(results))
        self.assertEqual(
            {c["code"] for c in cases.values() if c["group"] == "pairs"},
            {f"{s}>{t}" for s, t in permutations(LAYERS, 2)},
        )
        for key, case in cases.items():
            with self.subTest(case=key), tempfile.TemporaryDirectory() as work:
                policy = load(
                    "results/flip.yaml" if key == "flip" else "architecture.yaml"
                )
                d = Path(work)
                fixture(d, case, compile_policy(policy))
                inputs = (
                    sorted(d.glob("src/*/*.cs"))
                    + sorted(d.glob("src/*/*.csproj"))
                    + [d / "architecture.json"]
                )
                digest = hashlib.sha256(
                    b"".join(p.read_bytes() for p in inputs)
                ).hexdigest()
                row = results[key]
                self.assertEqual(digest, row["input"])
                for tool in ["CALM", "Guardian", "ArchLinterNet", "ArchUnitNET"]:
                    expected = case["expect"][0 if tool == "CALM" else 1]
                    if expected != "probe":
                        self.assertEqual(row[tool]["status"], expected, tool)
                    if row[tool]["status"] != "pass":
                        self.assertTrue(row[tool]["evidence"], tool)
        self.assertEqual(results["allow-SD"]["input"], results["flip"]["input"])
        self.assertNotEqual(
            results["allow-SD"]["CALM"]["status"], results["flip"]["CALM"]["status"]
        )


if __name__ == "__main__":
    unittest.main()

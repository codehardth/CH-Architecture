"""Change the saved evidence and check that the counts follow."""

from copy import deepcopy
import json
import unittest

from match import HERE, report, study

EVIDENCE = json.loads((HERE / "results/evidence.json").read_text())
CLOCK = "Core/purity/Clock.cs"


class Matching(unittest.TestCase):
    def setUp(self):
        self.data = deepcopy(EVIDENCE)
        self.all = self.data["runs"]["all"]["issues"]

    def level(self):
        return study(self.data)["levels"]["all"]

    def test_saved_report(self):
        self.assertEqual((HERE / "results/outcomes.md").read_text(), report(self.data))

    def test_same_line_with_another_cause_is_no_match(self):
        before = self.level()
        self.all.append([CLOCK, 4, "csharpsquid:S1854", "Remove this useless assignment"])
        self.assertEqual(before["sameCause"], self.level()["sameCause"])

    def test_rule_with_another_cause_text_is_no_match(self):
        before = self.level()
        # The clock rule on a line where ch-arch reports file access.
        self.all.append(["Core/purity/File.cs", 4, "csharpsquid:S6354", "Avoid using DateTime"])
        after = self.level()
        self.assertEqual(before["violations"], after["violations"])
        self.assertEqual(before["alone"] + 1, after["alone"])

    def test_label_counts(self):
        s = study(self.data)
        self.assertEqual((109, 51, 37), (s["cases"], s["violations"], s["controls"]))

    def test_dotnet_messages_are_not_sonarqube_findings(self):
        before = self.level()
        self.all.append([CLOCK, 4, "external_roslyn:CA2211", "Non-constant fields should not be visible"])
        after = self.level()
        self.assertEqual((before["issues"], before["dotnet"] + 1), (after["issues"], after["dotnet"]))

    def test_changed_case_stops_the_comparison(self):
        self.data["cases"] = "0" * 64
        with self.assertRaises(ValueError):
            study(self.data)

    def test_same_cause_on_another_line_is_no_match(self):
        before = self.level()
        for issue in self.all:
            if issue[0] == CLOCK and issue[2].endswith("S6354"):
                issue[1] += 1
        after = self.level()
        self.assertEqual(before["violations"] - 1, after["violations"])
        # It now looks like a clock read that only SonarQube reported.
        self.assertEqual(before["alone"] + 1, after["alone"])

    def test_finding_that_only_sonarqube_has_is_counted(self):
        self.data["ch"] = [f for f in self.data["ch"] if f[0] != CLOCK]
        self.assertEqual(1, self.level()["alone"])

    def test_unknown_rule_stops_the_comparison(self):
        self.all.append([CLOCK, 4, "csharpsquid:S0000", "New rule"])
        with self.assertRaises(ValueError):
            study(self.data)

    def test_lost_import_and_changed_native_result_are_visible(self):
        issues = self.data["runs"]["report"]["issues"]
        issues.remove(next(i for i in issues if "FC012" in i[2] and i[0] == CLOCK))
        issues.remove(next(i for i in issues if i[2].startswith("csharpsquid:")))
        kept = study(self.data)["imports"]["report"]
        self.assertEqual((101, 100, False), (kept["imported"], kept["located"], kept["nativeKept"]))


if __name__ == "__main__":
    unittest.main()

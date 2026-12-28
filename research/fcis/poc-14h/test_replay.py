"""Synthetic controls for the private replay protocol. No trial inputs or services required."""
import unittest

from replay import PROFILES, check_baseline, check_report


class ReplayTests(unittest.TestCase):
    def test_only_analyzer_may_change(self):
        pins = {"inputs": {"sample.cs": "source"}}
        profiles = {p: dict(samples=[[2, 6], [1, 4], [3, 2]], median=[2, 4], limits=[3, 6]) for p in PROFILES}
        base = dict(complete=True, freeze=pins, packages={"cli": "fixed", "analyzer": "old"}, profiles=profiles)
        candidate = {"cli": "fixed", "analyzer": "new"}
        check_baseline(base, pins, candidate, "cli")
        for invalid in [None, {}, dict(base, complete=False), dict(base, freeze={}),
                        dict(base, packages={"cli": "other"}), dict(base, profiles={})]:
            with self.assertRaises(ValueError):
                check_baseline(invalid, pins, candidate, "cli")
        for limits in [[], [3], [3, 600], [3, float("inf")]]:
            profiles["pragmatic-plus"]["limits"] = limits
            with self.assertRaisesRegex(ValueError, "baseline limits"):
                check_baseline(base, pins, candidate, "cli")

    def test_individual_findings_and_coverage_are_required(self):
        finding = dict(id="FC012", severity="error")
        report = dict(schema="ch.architecture/1", covered=["FC012", "FC012U", "AR004"],
                      status="block", exit=1, diagnostics=[finding])
        check_report(report)
        for change in [dict(covered=[]), dict(summary={}), dict(diagnostics=[]),
                       dict(diagnostics=[dict(finding, count=2)]),
                       dict(diagnostics=[dict(finding, severity="warning")])]:
            with self.assertRaises(ValueError):
                check_report(dict(report, **change))

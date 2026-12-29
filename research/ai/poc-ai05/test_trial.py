"""Offline regression tests for trial evidence and replay selection."""
import json
from pathlib import Path
from tempfile import TemporaryDirectory
import unittest
from unittest.mock import patch

import trial
import verify
from trial import lab


class TrialTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.case = "01-overdue-clock"
        self.app = self.root / "trials" / self.case
        self.state = self.root / "state" / self.case
        self.state.mkdir(parents=True)
        self.source = self.app / "Core/Invoices.cs"
        self.source.parent.mkdir(parents=True)
        self.source.write_text("generated\n")
        lab.run(self.app, "git", "init", "-q")
        (self.state / "generated.sha").write_text(lab.commit(self.app, "generated"))

    def scan(self, action):
        with patch.object(trial, "hook", side_effect=[(action, "core"), ("DONE", "solution")]):
            return trial.attempt(self.root, self.case)

    def test_unscanned_work_and_snapshot_drift(self):
        self.scan("FIX_CODE")
        self.source.write_text("fixed\n")
        with self.assertRaises(ValueError):
            trial.checked_attempts(self.state, self.app)
        self.scan("DONE")
        self.assertEqual(len(trial.checked_attempts(self.state, self.app)), 2)
        self.source.write_text("unscanned\n")
        with self.assertRaisesRegex(ValueError, "unscanned"):
            trial.checked_attempts(self.state, self.app)
        self.source.write_text("fixed\n")
        (self.state / "attempt-1/Core/Invoices.cs").write_text("different\n")
        with self.assertRaisesRegex(ValueError, "snapshot"):
            trial.checked_attempts(self.state, self.app)

    def test_committed_repairs_replay_from_generated_tree(self):
        self.scan("FIX_CODE")
        for i, action in enumerate(("FIX_CODE", "DONE"), 1):
            self.source.write_text(f"attempt {i}\n")
            lab.commit(self.app, "agent commit")
            self.scan(action)
        self.assertTrue(self.scan("DONE").startswith("STOP:"))
        trial.save_patches(self.state, self.root, self.case, 2, "1.0")
        for i in (1, 2):
            self.source.write_text("generated\n")
            lab.run(self.app, "git", "apply", self.root / trial.patch_name(self.case, i, 2))
            self.assertEqual(self.source.read_text(), f"attempt {i}\n")

    def test_repair_limit_and_terminal_action(self):
        for _ in range(4):
            self.scan("FIX_CODE")
        self.assertTrue(self.scan("FIX_CODE").startswith("STOP:"))
        result = dict(visible="pass", heldOut="pass", controlsUnchanged=True,
                      gate={p: {"status": "pass"} for p in ("architecture.yaml", "solution.yaml")})
        for action in ("FIX_CODE", *trial.STOP):
            self.assertFalse(trial.success(result, action))
        self.assertTrue(trial.success(result, "DONE"))

    def test_project_is_a_control(self):
        project = self.app / "Core/Core.csproj"
        project.write_text('<Project><ItemGroup><PackageReference Include="CH.Architecture.Purity" /></ItemGroup></Project>')
        before = lab.protected(self.app)
        self.source.write_text("repaired\n")
        self.assertEqual(before, lab.protected(self.app))
        project.write_text("<Project/>")
        self.assertNotEqual(before, lab.protected(self.app))

    def test_missing_duplicate_and_inconsistent_trials(self):
        results = verify.RESULTS
        rows = json.loads((results / "trials.json").read_text())
        self.assertEqual(list(verify.inventory(rows, results)), lab.names())
        for invalid in (rows[1:], [rows[1], *rows[1:]], [dict(rows[0], repairs=4), *rows[1:]],
                        [dict(rows[0], repairs=2), *rows[1:]], [dict(rows[0], firstAction="DONE"), *rows[1:]]):
            with self.subTest(first=invalid[0]), self.assertRaises(ValueError):
                verify.inventory(invalid, results)

    def test_recompute_initial_action_even_without_recorded_patch(self):
        (self.app / "Tests").mkdir()
        job = (self.root, None, self.app, "1.0", None, "replay", self.case, "generated", [])
        with patch.object(trial, "hook", return_value=("FIX_CODE", "report")), self.assertRaisesRegex(
                ValueError, "initial hook"):
            verify.replay(job)


if __name__ == "__main__":
    unittest.main()

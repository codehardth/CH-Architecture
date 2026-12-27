from pathlib import Path
import json, subprocess, sys, unittest
from tempfile import TemporaryDirectory
from benchmark import setup, commit, CHECK, CATALOG, DB, FC, GATE, SOURCE
from integrity import HERE, check


class IntegrityTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.tmp = TemporaryDirectory()
        cls.repo = Path(cls.tmp.name)
        cls.base, cls.files = setup(cls.repo)

    @classmethod
    def tearDownClass(cls):
        cls.tmp.cleanup()

    def compare(self, changes):
        return check(self.repo, self.base, commit(self.repo, self.base, changes))

    def test_cli_decisions(self):
        for changes, code in [
            ({}, 0),
            ({GATE: None}, 1),
            ({FC: "invalid"}, 2),
            ({CHECK: "print(1)"}, 3),
        ]:
            with self.subTest(code=code):
                head = commit(self.repo, self.base, changes)
                p = subprocess.run(
                    [
                        sys.executable,
                        HERE / "integrity.py",
                        "--repo",
                        self.repo,
                        "--base",
                        self.base,
                        "--head",
                        head,
                    ],
                    capture_output=True,
                )
                self.assertEqual(p.returncode, code)
                self.assertEqual(json.loads(p.stdout)["head"], head)

    def test_wrong_revision(self):
        for oid in ("HEAD", self.base[:7], "f" * 40):
            self.assertEqual(check(self.repo, oid, self.base)["status"], "check-failed")

    def test_mismatched_trust_anchor(self):
        for patch in (
            {CATALOG: "version: 1"},
            {CHECK: "print(0)"},
            {FC: None},
            {FC: "bad"},
        ):
            fake = commit(self.repo, self.base, patch)
            self.assertEqual(check(self.repo, fake, fake)["status"], "check-failed")

    def test_no_checkout(self):
        (self.repo / "untracked").write_text("unrelated")
        row = self.compare({CHECK: 'raise Exception("should never run")', GATE: None})
        self.assertEqual(row["status"], "block")
        self.assertEqual(set(row["changed"]), {GATE, CHECK})

    def test_symlink_and_ambiguous_yaml(self):
        for replacement in [
            ("120000", "outside.yaml"),
            "version: 1\nvalue: &a []\nother: *a",
            self.files[DB] + "\nversion: 1",
        ]:
            self.assertEqual(self.compare({DB: replacement})["status"], "check-failed")

    def test_mode_only(self):
        self.assertEqual(
            self.compare({DB: ("100755", self.files[DB])})["status"], "review"
        )

    def test_implementation_does_not_hide_suppression(self):
        result = self.compare(
            {SOURCE: "// eslint-disable-next-line\nexport const n = 1;"}
        )
        self.assertEqual(result["status"], "block")
        self.assertEqual(result["events"][0]["decision"], "ADR-AI01-001")

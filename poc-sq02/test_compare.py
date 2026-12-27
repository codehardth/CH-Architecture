import json
import unittest

from compare import current, measure
from export import HERE


class ImportTests(unittest.TestCase):
    def setUp(self):
        self.report = current()
        self.snapshot = json.loads((HERE / "results/single.json").read_text())

    def test_roundtrip_and_negative_controls(self):
        for mode, primary, secondary, ok in [
            ("single", 29, 37, True),
            ("absolute", 29, 9, False),
            ("relative", 0, 0, False),
        ]:
            snapshot = json.loads((HERE / "results" / (mode + ".json")).read_text())
            self.assertEqual(
                measure(self.report, snapshot),
                dict(primary=primary, secondary=secondary, complete=ok),
            )

    def test_omission_or_reordering(self):
        chain = next(row[-1] for row in self.snapshot["issues"] if len(row[-1]) >= 2)
        chain.reverse()
        self.assertFalse(measure(self.report, self.snapshot)["complete"])
        chain.pop()
        self.assertEqual(measure(self.report, self.snapshot)["secondary"], 36)

    def test_same_count_different_primary(self):
        rows = self.snapshot["issues"]
        rows[1] = rows[0]
        with self.assertRaises(ValueError):
            measure(self.report, self.snapshot)

    def test_missing_file(self):
        self.snapshot["files"].pop()
        with self.assertRaises(ValueError):
            measure(self.report, self.snapshot)

    def test_wrong_column_or_message(self):
        site = self.snapshot["issues"][0][-2]
        for index in (2, 5):
            with self.subTest(index=index):
                old = site[index]
                site[index] = None
                with self.assertRaises(ValueError):
                    measure(self.report, self.snapshot)
                site[index] = old

import unittest
from copy import deepcopy

from compare import compare


class PreviewTests(unittest.TestCase):
    def setUp(self):
        self.report = dict(status="block", exit=1, covered=["FC012", "FC012U", "AR004"],
                           diagnostics=[dict(file="Case.cs", line=line, column=1, id="FC012",
                                             message="Non-local write (strict policy): this.Qty")
                                        for line in range(1, 567)])
        self.data = dict(entities=[], approvedTypes=["App/Order"], mutations=[
            dict(strict="FC012", proposed="FC012", approved=True,
                 write=dict(file="Case.cs", line=line, column=1, receiver="App/Order",
                            declaringType="App/Parent", inherited=True, storage="auto-property"))
            for line in range(1, 567)])
        self.data["mutations"][0]["proposed"] = "FC012M"

    def test_match_position_and_keep_other_effects(self):
        self.report["diagnostics"].append(dict(file="Case.cs", line=1, column=9, id="FC012",
                                               message="Restricted API: System.DateTime.Now"))
        result = compare(self.data, self.report)
        self.assertEqual(1, result["inheritedDelta"])
        self.assertEqual(566, result["projectedErrors"])
        for bad in [dict(column=2), dict(line=2), dict(receiver="App/Other"),
                    dict(storage="custom-setter"), dict(inherited=False)]:
            edited = deepcopy(self.data)
            edited["mutations"][0]["write"].update(bad)
            with self.assertRaises(ValueError):
                compare(edited, self.report)

    def test_reject_lost_review_or_permission(self):
        self.data["mutations"][0]["approved"] = False
        with self.assertRaises(ValueError):
            compare(self.data, self.report)
        self.report["diagnostics"][1]["id"] = "FC012M"
        with self.assertRaisesRegex(ValueError, "existing self-write"):
            compare(self.data, self.report)

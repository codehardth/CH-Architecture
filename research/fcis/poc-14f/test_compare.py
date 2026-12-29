import json
import unittest
from copy import deepcopy
from hashlib import sha256
from pathlib import Path
from tempfile import TemporaryDirectory

from compare import check_reference, compare, run


class PreviewTests(unittest.TestCase):
    def setUp(self):
        self.report = dict(schema="ch.architecture/1", status="block", exit=1, covered=["FC012", "FC012U", "AR004"],
                           diagnostics=[dict(file="Case.cs", line=line, column=1, id="FC012",
                                             severity="error",
                                             message="Non-local write (strict policy): this.Qty")
                                        for line in range(1, 567)])
        self.data = dict(entities=[], approvedTypes=["App/Order"], mutations=[
            dict(strict="FC012", proposed="FC012", approved=True,
                 write=dict(file="Case.cs", line=line, column=1, receiver="App/Order",
                            declaringType="App/Parent", inherited=True, storage="auto-property"))
            for line in range(1, 567)])
        self.data["mutations"][0]["proposed"] = "FC012M"

    def test_match_position_and_keep_other_effects(self):
        self.report["diagnostics"].append(dict(file="Case.cs", line=1, column=9, id="FC012", severity="error",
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
        self.report["diagnostics"][1].update(id="FC012M", severity="warning")
        with self.assertRaisesRegex(ValueError, "existing self-write"):
            compare(self.data, self.report)

    def test_validate_installed_reviews_too(self):
        finding = self.report["diagnostics"][0]
        finding.update(id="FC012M", severity="warning", selfType="Order")
        m = self.data["mutations"][0]
        m["write"].update(inherited=False, declaringType="App/Order")
        self.assertEqual(compare(self.data, self.report)["inheritedDelta"], 0)
        for target, bad in [(finding, dict(selfType="Different")), (finding, dict(severity="error")),
                            (m, dict(approved=False)), (self.data, dict(approvedTypes=[])),
                            (m["write"], dict(storage="other-receiver"))]:
            with self.subTest(bad=bad):
                original = target.copy()
                target.update(bad)
                with self.assertRaises(ValueError):
                    compare(self.data, self.report)
                target.update(original)

    def test_equal_counts_do_not_prove_reference_coverage(self):
        self.report["diagnostics"].extend(
            dict(file="Case.cs", line=n, column=9, id="FC012", severity="error",
                 message="Restricted API: System.DateTime.Now") for n in range(1, 117))
        reference = deepcopy(self.report)
        check_reference(self.report, reference)
        self.report["diagnostics"][-1]["message"] = "External collection mutation"
        with self.assertRaisesRegex(ValueError, "protected"):
            check_reference(self.report, reference)

    def test_missing_build_input_fails_before_discovery(self):
        with TemporaryDirectory() as tmp:
            root = Path(tmp)
            source = root / "source"
            source.mkdir()
            pins = {"Directory.Build.props": sha256(b"<Project/>").hexdigest()}
            for i in range(160):
                path = source / f"Case{i}.cs"
                path.touch()
                pins[path.name] = sha256(b"").hexdigest()
            (root / "metrics.json").write_text(json.dumps(dict(complete=True, freeze=dict(inputs=pins))))
            with self.assertRaisesRegex(ValueError, "missing or unexpected input"):
                run(source, root, root)

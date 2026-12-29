using Documents;

// Faults in the inputs themselves, plus the driver checks that need no server.
public static class Controls
{
    public static string[] Verify(Capture capture)
    {
        var trial = Cases.All[1];
        var declared = Study.Declared(trial, capture.Samples[1].Observed);
        var actual = capture.Samples[1].Observed;
        var done = new List<string>();
        void Expect(string name, Verdict verdict, string? code, Declaration d, Snapshot s)
        {
            var result = Agreement.Check(d, s);
            if (result.Verdict != verdict || code != null && !result.Violations.Concat(result.Reviews).Any(f => f.Code == code))
                throw new InvalidOperationException($"Control failed: {name}");
            done.Add($"{name}: {verdict}");
        }
        Expect("No declared version", Verdict.CheckFailed, "InvalidDeclaration", declared with { Versions = [] }, actual);
        Expect("Writer on an undeclared version", Verdict.CheckFailed, "InvalidDeclaration", declared with { Versions = [1] }, actual);
        Expect("Same reader twice", Verdict.CheckFailed, "InvalidDeclaration", declared with { Readers = [declared.Readers[0], declared.Readers[0]] }, actual);
        Expect("Same writer twice", Verdict.CheckFailed, "InvalidDeclaration", declared with { Writers = [declared.Writers[0], declared.Writers[0]] }, actual);
        Expect("Shape without documents", Verdict.CheckFailed, "InvalidSnapshot", declared, actual with { Stored = [actual.Stored[0] with { Count = 0 }] });
        Expect("Same field twice in a shape", Verdict.CheckFailed, "InvalidSnapshot", declared, actual with
        {
            Stored = [new(actual.Stored[0].Shape with { Fields = [actual.Stored[0].Shape.Fields[0], actual.Stored[0].Shape.Fields[0]] }, 1)]
        });
        Expect("Whole save without a sample", Verdict.Review, "UnknownSave", declared with
        {
            Readers = [declared.Readers[0], declared.Readers[1] with { SavesWhole = true }]
        }, actual);
        Expect("More shapes than documents", Verdict.CheckFailed, "InvalidSnapshot", declared, actual with { Documents = 1 });
        Expect("Unknown validation level", Verdict.CheckFailed, "InvalidSnapshot", declared, actual with { Validator = actual.Validator! with { Level = "Strict" } });
        Expect("Only some documents scanned", Verdict.Review, "PartialScan", declared, actual with { Documents = 1000 });
        Expect("Validation switched off", Verdict.Block, "ValidatorNotEnforced", declared, actual with { Validator = actual.Validator! with { Level = "off" } });
        Expect("Stored order reversed", Verdict.Pass, null, declared, actual with { Stored = actual.Stored.Reverse().ToArray() });
        Expect("Empty collection", Verdict.Pass, null, declared, new(actual.Validator, [], 0));

        var shapes = Cases.All.Zip(capture.Samples).SelectMany(p => MongoLab.Probes(p.First, p.Second.Observed)).ToArray();
        foreach (var shape in shapes) Clients.Confirm(shape);
        done.Add($"Driver and model agree on {shapes.Length * Clients.Count} reads");
        return done.ToArray();
    }
}

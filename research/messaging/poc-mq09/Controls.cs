using ArchitectureDrift;

public static class Controls
{
    public static readonly Right AnalyticsRead = new(Operation.Read, "analytics", "stock");

    public static void Verify(Flow[] flows, Samples samples)
    {
        var standard = samples.Access.Single(a => a.Name == "standard").Probes;
        var clean = Drift.Inspect(flows, [], false, standard);
        var repeated = standard[0];
        var unexpected = repeated with { Right = repeated.Right with { Service = "other" } };
        Probe[][] invalid = [
            [.. standard, repeated],
            [.. standard, repeated with { Allowed = !repeated.Allowed }],
            [.. standard.Skip(1), unexpected]
        ];
        foreach (var broken in invalid)
        {
            var bad = Drift.Inspect(flows, [], false, broken);
            if (Drift.Compare(clean, bad).Verdict != "CheckFailed" || Drift.Compare(bad, clean).Verdict != "CheckFailed")
                throw new InvalidOperationException("Invalid probes became a policy decision");
        }

        // A refused operation needs a new measurement before it counts as repaired.
        var required = new Right(Operation.Read, "inventory", "stock");
        var denied = Drift.Inspect(flows, [], false,
            standard.Select(p => p.Right == required ? p with { Allowed = false } : p).ToArray());
        var unmeasured = Drift.Inspect(flows, [], false, standard.Where(p => p.Right != required).ToArray());
        if (Drift.Compare(denied, unmeasured) is not
                { Verdict: "Review", Resolved: [], Unverified: [{ Code: "Denied", Subject: "read/inventory/stock" }] } ||
            Drift.Compare(denied, clean) is not { Verdict: "Pass", Resolved: [{ Code: "Denied" }] })
            throw new InvalidOperationException("Unmeasured operation counted as repaired");

        // Silence about one event says nothing about another event whose name starts the same way.
        var late = new Inspection([new("WrongKey", "OrderCreatedLate/late")], []);
        var quiet = new Inspection([], [new("NotObserved", "OrderCreated")]);
        if (Drift.Compare(late, quiet) is not { Resolved: [{ Code: "WrongKey" }], Unverified: [] })
            throw new InvalidOperationException("Event name matched by prefix");

        // Deleting or duplicating a receipt must fail capture validation, even on offline replay.
        var registered = samples.Traces[0];
        var input = registered.Observation;
        Receipt[][] damaged = [[.. input.Receipts.Skip(1)], [.. input.Receipts, input.Receipts[0]]];
        foreach (var receipts in damaged)
        {
            var trial = registered with { Observation = input with { Receipts = receipts } };
            try { Projection.RoundTrip(trial, 0, Fixtures.Traces()[0]); }
            catch (InvalidDataException) { continue; }
            throw new InvalidOperationException("Broken capture accepted");
        }
    }
}

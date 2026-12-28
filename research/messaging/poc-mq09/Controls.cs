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

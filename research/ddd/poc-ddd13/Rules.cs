namespace Billing;

// Synthetic Billing policy. The real treatment of previous-period drafts needs owner review.
public static class Rules
{
    private static bool InRange(int amount) => amount is >= 1 and <= 100_000;

    public static bool ValidPeriod(int period) =>
        period is >= 100001 and <= 999912 && period % 100 is >= 1 and <= 12;

    public static Decision Price(Invoice candidate) =>
        InRange(candidate.Amount) ? new("accepted", candidate) : new("amount", null);

    public static bool CanReload(Invoice row) =>
        row.Id > 0 && row.Revision > 0 && ValidPeriod(row.Period) && InRange(row.Amount) &&
        row.Stage is "draft" or "issued" or "closed";
}

using Billing;

namespace Phase5;

public sealed record InvoiceIssued(string CommandKey, int InvoiceId, int Revision, int Amount);
public sealed record IssueResult(Invoice? Save, InvoiceIssued? Raised);

public static class Issue
{
    public static IssueResult Decide(Invoice row, string key, int period)
    {
        var decision = Lifecycle.Apply(row, new(key, "issue", row.Id, row.Amount), period);
        return decision.Save is { } next
            ? new(next, new(key, next.Id, next.Revision, next.Amount))
            : new(null, null);
    }
}

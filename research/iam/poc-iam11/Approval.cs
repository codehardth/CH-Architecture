namespace Policy;

public sealed record Actor(string? Employee, string? Tenant, string? Department, long? Limit);
public sealed record Invoice(string? Owner, string? Tenant, string? Department, long? Amount, string? Currency, string? State);
public sealed record Conditions(int? HourUtc, bool? Frozen);

public static class Approval
{
    public static string Decide(Actor a, Invoice r, Conditions env)
    {
        if (string.IsNullOrWhiteSpace(a.Employee) || string.IsNullOrWhiteSpace(a.Tenant) ||
            string.IsNullOrWhiteSpace(a.Department) || a.Limit == null) return "MissingSubject";
        if (string.IsNullOrWhiteSpace(r.Owner) || string.IsNullOrWhiteSpace(r.Tenant) ||
            string.IsNullOrWhiteSpace(r.Department) || r.Amount == null || r.Currency == null || r.State == null)
            return "MissingResource";
        if (env.HourUtc == null || env.Frozen == null) return "MissingEnvironment";
        if (a.Tenant != r.Tenant) return "Tenant";
        if (a.Department != r.Department) return "Department";
        if (a.Employee == r.Owner) return "SelfApproval";
        if (r.Currency != "THB") return "Currency";
        if (r.State != "Pending") return "State";
        if (r.Amount <= 0 || r.Amount > a.Limit) return "Amount";
        if (env.HourUtc < 2 || env.HourUtc >= 10 || env.Frozen == true) return "Window";
        return "Allow";
    }
}

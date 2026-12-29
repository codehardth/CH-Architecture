namespace Parity;

// "Status" on the worker is an application decision with HTTP-equivalent codes.
// An invocation counts only after authorization reaches the shared operation.
public sealed record Receipt(int Status, int Calls);
public sealed record Decision(string Policy, string Mapping);
public static class Compare
{
    private static bool Consistent(bool authenticated, Receipt r) =>
        r.Status == 204 && authenticated && r.Calls == 1 ||
        r.Status == (authenticated ? 403 : 401) && r.Calls == 0;

    public static Decision Inspect(bool authenticated, bool granted, bool intended, Receipt api, Receipt worker)
    {
        var mapping = granted == intended ? "Aligned" : granted ? "Excess" : "Missing";
        if (!Consistent(authenticated, api) || !Consistent(authenticated, worker) || granted && !authenticated)
            return new("InvalidEvidence", mapping);
        var http = api.Calls == 1;
        var message = worker.Calls == 1;
        var policy = http == message
            ? http == granted ? "Aligned" : http ? "BothWeaker" : "BothStricter"
            : granted ? http ? "WorkerStricter" : "ApiStricter"
            : http ? "ApiWeaker" : "WorkerWeaker";
        return new(policy, mapping);
    }
}

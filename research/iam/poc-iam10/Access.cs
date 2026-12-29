namespace Policy;

public static class Access
{
    public static string Evaluate(int expected, int status, bool challenge, int effects)
    {
        // A server error or a missing route is not an authorization decision.
        if (status is not (200 or 401 or 403) || challenge != (status == 401) || effects != (status == 200 ? 1 : 0))
            return "InvalidEvidence";
        if (expected == status) return "Aligned";
        if (status == 200) return "Excess";
        return expected == 200 ? "Missing" : "WrongDenial";
    }
}

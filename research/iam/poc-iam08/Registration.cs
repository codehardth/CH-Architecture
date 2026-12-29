namespace Policy;

public sealed record Client(bool? Enabled, bool? Public, bool? Code, bool? Service, bool? Implicit,
    bool? Password, string? Authentication, string? Challenge, bool? RedirectsPresent, bool? RedirectsSafe,
    bool OtherGrant);
public sealed record Finding(string Verdict, string Type, string[] Reasons);

public static class Registration
{
    public static Finding Inspect(Client c)
    {
        var type = c.Public == true ? "Browser" : c.Public == false && c.Service == true ? "Machine" :
            c.Public == false && c.Code == true ? "Web" : "Unknown";
        var interactive = type is "Browser" or "Web";
        string?[] checks = [
            c.Password == true ? "PasswordGrant" : null,
            c.Implicit == true ? "ImplicitFlow" : null,
            c.OtherGrant ? "UnsupportedGrant" : null,
            c.Public == true && c.Service == true ? "PublicMachine" : null,
            c.Service == true && c.Code == true ? "MixedFlows" : null,
            c.Code == false && c.Service == false ? "NoSupportedGrant" : null,
            c.Public == false && c.Authentication != null &&
                c.Authentication is not
                    ("client-secret" or "client-jwt" or "client-secret-jwt" or "client-x509") ? "ClientAuthentication" : null,
            interactive && c.Challenge != "S256" ? "RequireS256" : null,
            interactive && c.RedirectsPresent == false ? "MissingRedirect" : null,
            interactive && c.RedirectsSafe == false ? "UntrustedRedirect" : null,
            type == "Machine" && c.RedirectsPresent == true ? "MachineRedirect" : null
        ];
        var reasons = checks.OfType<string>().ToArray();
        var incomplete = c.Enabled != true || c.Code == null || c.Service == null || c.Public == null ||
            c.Implicit == null || c.Password == null || c.RedirectsPresent == null ||
            interactive && c.RedirectsSafe == null || c.Public == false && c.Authentication == null;
        return new(c.Enabled == false ? "Review" : reasons.Length > 0 ? "Block" :
            incomplete ? "Review" : "Pass", type, reasons);
    }
}

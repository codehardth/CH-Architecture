using System.Text.Json;
using Policy;

namespace Lab;

public sealed record RegistrationRow(string Case, Finding Finding);
public static class Inspect
{
    private const string Pkce = "pkce.code.challenge.method";
    // Keycloak stores these switches as attributes. They are off when absent.
    private static readonly string[] Grants = ["oauth2.device.authorization.grant.enabled", "oidc.ciba.grant.enabled",
        "standard.token.exchange.enabled", "oauth2.jwt.authorization.grant.enabled"];
    public static readonly string[] Attributes = [Pkce, .. Grants];

    public static Client Read(JsonElement element)
    {
        bool? Flag(string name) => element.TryGetProperty(name, out var flag) ? flag.GetBoolean() : null;
        string? auth = element.TryGetProperty("clientAuthenticatorType", out var kind) ? kind.GetString() : null;
        string? Attribute(string name) => element.TryGetProperty("attributes", out var attributes) &&
            attributes.TryGetProperty(name, out var value) ? value.GetString() : null;
        string[]? urls = element.TryGetProperty("redirectUris", out var list) ? list.Deserialize<string[]>() : null;
        return new(Flag("enabled"), Flag("publicClient"), Flag("standardFlowEnabled"), Flag("serviceAccountsEnabled"),
            Flag("implicitFlowEnabled"), Flag("directAccessGrantsEnabled"), auth, Attribute(Pkce), urls?.Any(),
            urls?.All(url => url == "https://portal.example.invalid/callback"),
            Grants.Any(name => string.Equals(Attribute(name), "true", StringComparison.OrdinalIgnoreCase)));
    }

    public static RegistrationRow[] Run(JsonElement[] clients)
    {
        var apps = clients.ToDictionary(x => x.GetProperty("clientId").GetString()!);
        var results = new List<RegistrationRow>();
        void Check(string name, Client client, string type, string verdict, params string[] reasons)
        {
            var result = Registration.Inspect(client);
            if (result.Type != type || result.Verdict != verdict || !result.Reasons.SequenceEqual(reasons))
                throw new InvalidDataException(name);
            results.Add(new(name, result));
        }
        foreach (var name in Known.All)
            Check(name, Read(apps[name]), name == "portal" ? "Browser" : "Machine", "Pass");
        if (apps.Count != Known.All.Length) throw new InvalidDataException("Unexpected clients");
        var browser = apps["portal"];
        var machine = Read(apps["reader"]);
        Client Change(string field, object? value)
        {
            var copy = browser.Deserialize<Dictionary<string, JsonElement>>()!;
            if (value == null) copy.Remove(field);
            else copy[field] = JsonSerializer.SerializeToElement(value);
            return Read(JsonSerializer.SerializeToElement(copy));
        }
        Check("missing PKCE", Change("attributes", null), "Browser", "Block", "RequireS256");
        Check("plain PKCE", Change("attributes", new Dictionary<string,string> { ["pkce.code.challenge.method"] = "plain" }),
            "Browser", "Block", "RequireS256");
        foreach (var value in new[] { "http://portal.example.invalid/callback", "https://portal.example.invalid/*",
            "https://portal.example.invalid/callback#fragment", "https://other.example.invalid/callback" })
            Check(value, Change("redirectUris", new[] { "https://portal.example.invalid/callback", value }),
                "Browser", "Block", "UntrustedRedirect");
        Check("empty redirect", Change("redirectUris", Array.Empty<string>()), "Browser", "Block", "MissingRedirect");
        Check("unknown redirect inventory", Change("redirectUris", null), "Browser", "Review");
        Check("implicit", Change("implicitFlowEnabled", true), "Browser", "Block", "ImplicitFlow");
        Check("password", Change("directAccessGrantsEnabled", true), "Browser", "Block", "PasswordGrant");
        Check("public service", Change("serviceAccountsEnabled", true), "Browser", "Block", "PublicMachine", "MixedFlows");
        Check("disabled", Change("enabled", false), "Browser", "Review");
        Check("confidential web", Read(browser) with { Public = false, Authentication = "client-secret" }, "Web", "Pass");
        Check("unknown secret type", machine with { Authentication = null }, "Machine", "Review");
        Check("no client authentication", machine with { Authentication = "none" }, "Machine", "Block", "ClientAuthentication");
        Check("machine callback", machine with { RedirectsPresent = true }, "Machine", "Block", "MachineRedirect");
        return results.ToArray();
    }
}

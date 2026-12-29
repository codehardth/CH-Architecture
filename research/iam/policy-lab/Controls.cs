using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Policy;

namespace Lab;

// Cases that a correctly configured issuer never produces. They need no server and run in every mode.
public static class Controls
{
    private static void Require(bool condition, string label)
    {
        if (!condition) throw new InvalidDataException("Control " + label);
    }

    public static int Rules()
    {
        var count = 0;
        void Same(string label, string actual, string expected)
        {
            Require(actual == expected, $"{label} expected {expected}, observed {actual}");
            count++;
        }
        var machine = new Client(true, false, false, true, false, false, "client-secret", null, false, null, false);
        var web = new Client(true, false, true, false, false, false, "client-secret", "S256", true, true, false);
        var browser = web with { Public = true, Authentication = null };
        void Registered(string label, Client client, string expected)
        {
            var result = Registration.Inspect(client);
            Same(label, string.Join(" ", result.Reasons.Prepend(result.Verdict)), expected);
        }
        foreach (var kind in new[] { "client-secret", "client-jwt", "client-secret-jwt", "client-x509" })
            Registered(kind, machine with { Authentication = kind }, "Pass");
        Registered("public client ignores its authenticator", browser with { Authentication = "none" }, "Pass");
        Registered("web without PKCE", web with { Challenge = null }, "Block RequireS256");
        Registered("web without redirect", web with { RedirectsPresent = false }, "Block MissingRedirect");
        Registered("web with foreign redirect", web with { RedirectsSafe = false }, "Block UntrustedRedirect");
        Registered("no grant", web with { Code = false }, "Block NoSupportedGrant");
        Registered("other grant", machine with { OtherGrant = true }, "Block UnsupportedGrant");
        foreach (var (label, client) in new (string, Client)[] {
            ("enabled", machine with { Enabled = null }), ("type", machine with { Public = null }),
            ("code", machine with { Code = null }), ("service", web with { Service = null }),
            ("implicit", machine with { Implicit = null }), ("password", machine with { Password = null }),
            ("redirect list", machine with { RedirectsPresent = null }), ("redirect value", web with { RedirectsSafe = null }) })
            Registered("unknown " + label, client, "Review");
        foreach (var name in Inspect.Attributes.Skip(1))
            Require(Inspect.Read(JsonSerializer.SerializeToElement(new { attributes = new Dictionary<string, string>
                { [name] = "true" } })).OtherGrant && ++count > 0, name);
        Require(!Inspect.Read(JsonSerializer.SerializeToElement(new { attributes = new Dictionary<string, string>
            { [Inspect.Attributes[1]] = "false" } })).OtherGrant && ++count > 0, "disabled grant");

        foreach (var suffix in new[] { "/*", "*", "?next=x" })
            Require(Inspect.Read(JsonSerializer.SerializeToElement(new { redirectUris = new[]
                { "https://portal.example.invalid/callback" + suffix } })).RedirectsSafe == false && ++count > 0, suffix);

        Same("lost grant", Access.Evaluate(200, 403, false, 0), "Missing");
        Same("unexpected forbid", Access.Evaluate(401, 403, false, 0), "WrongDenial");
        Same("unexpected challenge", Access.Evaluate(403, 401, true, 0), "WrongDenial");
        Same("anonymous access", Access.Evaluate(401, 200, false, 1), "Excess");
        foreach (var status in new[] { 404, 500 })
            Same("status " + status, Access.Evaluate(403, status, false, 0), "InvalidEvidence");

        var actor = new Actor("approver", "north", "shipping", 10000);
        var bill = new Invoice("requester", "north", "shipping", 10000, "THB", "Pending");
        void Decided(string label, Actor who, Invoice row, string expected) =>
            Same(label, Approval.Decide(who, row, new(2, false)), expected);
        Decided("valid approval", actor, bill, "Allow");
        foreach (var blank in new[] { null, "", " " })
        {
            Decided("employee", actor with { Employee = blank }, bill, "MissingSubject");
            Decided("tenant", actor with { Tenant = blank }, bill with { Tenant = blank }, "MissingSubject");
            Decided("department", actor with { Department = blank }, bill with { Department = blank }, "MissingSubject");
            Decided("invoice owner", actor, bill with { Owner = blank }, "MissingResource");
            Decided("invoice tenant", actor, bill with { Tenant = blank }, "MissingResource");
            Decided("invoice department", actor, bill with { Department = blank }, "MissingResource");
        }
        Decided("invoice currency", actor, bill with { Currency = null }, "MissingResource");
        Decided("invoice state", actor, bill with { State = null }, "MissingResource");

        Same("same status for another reason", Parity.Compare(403, 403, 403, true, false), "Diverged");
        Same("unsupported challenge", Parity.Compare(200, 200, 401, false, false), "UnsupportedDecision");
        return count;
    }

    // Tokens from a local key reach the same API, so each case changes one property of an accepted token.
    public static async Task<int> Tokens()
    {
        using var rsa = RSA.Create(2048);
        using var foreign = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "control" };
        var jwks = JsonSerializer.SerializeToElement(new { keys = new[] { new { kty = "RSA", use = "sig", kid = "control",
            n = Base64UrlEncoder.Encode(rsa.ExportParameters(false).Modulus),
            e = Base64UrlEncoder.Encode(rsa.ExportParameters(false).Exponent) } } });
        const string kc = "http://127.0.0.1:1/realms/ch-disc03", other = "http://127.0.0.1:2/";
        await using var api = await Runtime.Start([new("Keycloak", kc, jwks, []), new("OpenIddict", other, jwks, [])],
            Scenarios.All());
        var handler = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false };
        var count = 0;
        async Task Check(string label, string expected, Action<SecurityTokenDescriptor>? change = null,
            string provider = "Keycloak")
        {
            var now = DateTime.UtcNow;
            var token = new SecurityTokenDescriptor
            {
                Issuer = provider == "Keycloak" ? kc : other, Audience = "orders",
                TokenType = provider == "Keycloak" ? "JWT" : "at+jwt",
                NotBefore = now.AddMinutes(-5), Expires = now.AddMinutes(5),
                SigningCredentials = new(key, SecurityAlgorithms.RsaSha256),
                Claims = provider == "Keycloak"
                    ? new Dictionary<string, object> { ["permission"] = "order.approve", ["employee"] = "approver",
                        ["tenant"] = "north", ["department"] = "shipping", ["limit_minor"] = "10000" }
                    : new Dictionary<string, object> { ["scope"] = "order.read order.approve", ["employee_id"] = "approver",
                        ["org"] = "north", ["unit"] = "shipping", ["cap"] = "10000" }
            };
            change?.Invoke(token);
            var reply = await api.Request(provider, handler.CreateToken(token), "approve", "exact-limit");
            var status = expected switch { "Allow" => 200, "Challenge" => 401, _ => 403 };
            Require(reply == new Receipt(status, status == 401, status == 200 ? 1 : 0, expected),
                $"{provider} {label} observed {reply.Status} {reply.Reason}");
            count++;
        }
        foreach (var provider in new[] { "Keycloak", "OpenIddict" })
        {
            await Check("accepted", "Allow", null, provider);
            await Check("issuer", "Challenge", t => t.Issuer = "http://127.0.0.1:3/", provider);
            await Check("audience", "Challenge", t => t.Audience = "billing", provider);
            await Check("expired", "Challenge", t => t.Expires = DateTime.UtcNow.AddSeconds(-30), provider);
            await Check("not yet valid", "Challenge", t => t.NotBefore = DateTime.UtcNow.AddMinutes(2), provider);
            await Check("foreign key", "Challenge", t => t.SigningCredentials =
                new(new RsaSecurityKey(foreign) { KeyId = "control" }, SecurityAlgorithms.RsaSha256), provider);
            await Check("unsigned", "Challenge", t => t.SigningCredentials = null, provider);
            await Check("algorithm", "Challenge", t => t.SigningCredentials = new(key, SecurityAlgorithms.RsaSha512), provider);
            await Check("type", "Challenge", t => t.TokenType = provider == "Keycloak" ? "at+jwt" : "JWT", provider);
        }
        await Check("no tenant", "MissingSubject", t => t.Claims.Remove("tenant"));
        await Check("two tenants", "MissingSubject", t => t.Claims["tenant"] = new[] { "north", "south" });
        await Check("no employee", "MissingSubject", t => t.Claims.Remove("employee"));
        await Check("employee under the other name", "MissingSubject", t =>
        {
            t.Claims.Remove("employee");
            t.Claims["employee_id"] = "approver";
        });
        await Check("signed limit", "MissingSubject", t => t.Claims["limit_minor"] = "+10000");
        await Check("padded limit", "MissingSubject", t => t.Claims["limit_minor"] = " 10000");
        await Check("joined permissions", "Permission", t => t.Claims["permission"] = "order.read order.approve");
        await Check("similar permission", "Permission", t => t.Claims["permission"] = "pre.order.approve");
        await Check("similar scope", "Permission", t => t.Claims["scope"] = "pre.order.approve", "OpenIddict");
        return count;
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Probes;

// Keycloak only issues tokens that pass. These are signed by a throwaway key and differ in one property,
// so each setting in Packet.Parameters must reject something. Nothing here contacts a server.
public static class TokenControls
{
    private const string Client = "probe-read";
    private const string Issuer = "http://127.0.0.1:1/realms/ch-disc03";

    public static async Task<int> Run()
    {
        using var trusted = RSA.Create(2048);
        using var stranger = RSA.Create(2048);
        var open = trusted.ExportParameters(false);
        var jwks = JsonSerializer.SerializeToElement(new
        {
            keys = new[] { new { kty = "RSA", kid = "control", use = "sig",
                n = Base64UrlEncoder.Encode(open.Modulus), e = Base64UrlEncoder.Encode(open.Exponent) } }
        });
        var now = DateTime.UtcNow;

        string Token(RSA key, string issuer = Issuer, string audience = "ch-orders", string client = Client,
            int start = -60, int end = 600, string algorithm = SecurityAlgorithms.RsaSha256) =>
            new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer, Audience = audience,
                IssuedAt = now.AddSeconds(start), NotBefore = now.AddSeconds(start), Expires = now.AddSeconds(end),
                Claims = new Dictionary<string, object> { ["azp"] = client, ["permission"] = new[] { "order.read" } },
                SigningCredentials = new(new RsaSecurityKey(key) { KeyId = "control" }, algorithm)
            });

        async Task<string> Outcome(string token)
        {
            try
            {
                var result = await new Packet(default, Issuer, jwks, new() { [Client] = token }).Validate(Client);
                return result.Accepted ? string.Join(",", result.Permissions) : "Rejected";
            }
            catch (InvalidDataException e)
            {
                return e.Message;
            }
        }

        const string refused = "Unexpected token rejection";
        (string Name, string Token, string Expected)[] cases = [
            ("valid", Token(trusted), "order.read"),
            ("audience", Token(trusted, audience: "ch-billing"), "Rejected"),
            ("signature", Token(stranger), refused),
            ("signature before audience", Token(stranger, audience: "ch-billing"), refused),
            ("issuer", Token(trusted, issuer: Issuer + "-other"), refused),
            ("expired", Token(trusted, start: -600, end: -5), refused),
            ("not yet valid", Token(trusted, start: 300), refused),
            ("algorithm", Token(trusted, algorithm: SecurityAlgorithms.RsaSha512), refused),
            ("client", Token(trusted, client: "probe-write"), "Client mismatch")
        ];
        foreach (var (name, token, expected) in cases)
            if (await Outcome(token) != expected) throw new InvalidDataException("Token control " + name);
        return cases.Length;
    }
}

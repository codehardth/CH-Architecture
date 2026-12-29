using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Probes;

// Keycloak only issues tokens that pass. These are signed by a throwaway key, so a study can change
// one property at a time. Nothing here contacts a server.
public sealed class ForgedTokens : IDisposable
{
    public const string Issuer = "http://127.0.0.1:1/realms/ch-disc03";
    private readonly RSA trusted = RSA.Create(2048);
    private readonly RSA stranger = RSA.Create(2048);
    private readonly DateTime now = DateTime.UtcNow;

    public JsonElement Jwks
    {
        get
        {
            var open = trusted.ExportParameters(false);
            return JsonSerializer.SerializeToElement(new
            {
                keys = new[] { new { kty = "RSA", kid = "control", use = "sig",
                    n = Base64UrlEncoder.Encode(open.Modulus), e = Base64UrlEncoder.Encode(open.Exponent) } }
            });
        }
    }

    public string Create(string client, string audience = "ch-orders", string issuer = Issuer, bool known = true,
        int start = -60, int end = 600, string algorithm = SecurityAlgorithms.RsaSha256) =>
        new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = issuer, Audience = audience,
            IssuedAt = now.AddSeconds(start), NotBefore = now.AddSeconds(start), Expires = now.AddSeconds(end),
            Claims = new Dictionary<string, object>
            {
                ["sub"] = "control", ["azp"] = client, ["permission"] = new[] { "order.read" }
            },
            SigningCredentials = new(new RsaSecurityKey(known ? trusted : stranger) { KeyId = "control" }, algorithm)
        });

    // Every token here must be refused before its audience or client matters.
    public (string Name, string Token)[] Refused(string client) => [
        ("signature", Create(client, known: false)),
        ("signature before audience", Create(client, audience: "ch-billing", known: false)),
        ("issuer", Create(client, issuer: Issuer + "-other")),
        ("expired", Create(client, start: -600, end: -5)),
        ("not yet valid", Create(client, start: 300)),
        ("algorithm", Create(client, algorithm: SecurityAlgorithms.RsaSha512))
    ];

    public void Dispose()
    {
        trusted.Dispose();
        stranger.Dispose();
    }
}

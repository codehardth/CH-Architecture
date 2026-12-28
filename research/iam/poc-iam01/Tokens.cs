using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;

// Synthetic credentials stay in this process. The application sees only a verification key.
public sealed class Tokens : IDisposable
{
    private readonly RSA signer = RSA.Create(2048);
    private readonly RSA other = RSA.Create(2048);
    public const string Issuer = "https://login.example.invalid/realms/orders";
    public SecurityKey[] Keys => [new RsaSecurityKey(signer.ExportParameters(false))];

    public Dictionary<string, string?> Cases()
    {
        var now = DateTime.UtcNow;
        string Issue(string? audience = "ch-orders", string issuer = Issuer, bool staff = true,
            int from = -5, int? until = 10, bool otherSigner = false)
        {
            var credentials = new SigningCredentials(new RsaSecurityKey(otherSigner ? other : signer), SecurityAlgorithms.RsaSha256);
            return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer, Audience = audience, IssuedAt = now.AddMinutes(Math.Min(0, from)),
                NotBefore = now.AddMinutes(from), Expires = until.HasValue ? now.AddMinutes(until.Value) : null,
                Claims = staff ? new Dictionary<string, object> { ["staff"] = "yes" } : new Dictionary<string, object>(),
                SigningCredentials = credentials
            });
        }
        return new()
        {
            ["None"] = null, ["Orders"] = Issue(), ["Billing"] = Issue("ch-billing"), ["NoStaff"] = Issue(staff: false),
            ["OtherIssuer"] = Issue(issuer: "https://login.example.invalid/realms/elsewhere"),
            ["OtherAudience"] = Issue("unrelated"), ["MissingAudience"] = Issue(null),
            ["NoExpiry"] = Issue(until: null), ["Expired"] = Issue(from: -30, until: -10),
            ["Future"] = Issue(from: 10, until: 30), ["OtherSigner"] = Issue(otherSigner: true)
        };
    }

    public void Dispose()
    {
        signer.Dispose();
        other.Dispose();
    }
}

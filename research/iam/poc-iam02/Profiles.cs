using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System.Security.Cryptography;

public sealed class Profiles : IDisposable
{
    private readonly RSA signer = RSA.Create(2048);
    public const string Issuer = "https://realm.example.invalid";
    public SecurityKey[] Keys => [new RsaSecurityKey(signer.ExportParameters(false))];
    public Dictionary<string, string?> Issue()
    {
        var now = DateTime.UtcNow;
        string Token(string? permission = null, string? role = null)
        {
            var claims = new Dictionary<string, object>();
            if (permission != null) claims.Add("permission", permission);
            if (role != null) claims.Add("role", role);
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = Issuer, Audience = "ch-orders", Expires = now.AddMinutes(10),
                Claims = claims, SigningCredentials = new SigningCredentials(new RsaSecurityKey(signer), SecurityAlgorithms.RsaSha256)
            });
        }
        return new()
        {
            ["Anonymous"] = null, ["Signed"] = Token(), ["Reader"] = Token("order.read"),
            ["Writer"] = Token("order.write"), ["Invoice"] = Token("invoices.read"),
            ["Manager"] = Token(role: "manager"), ["ManagerInvoice"] = Token("invoices.read", "manager"),
            ["AuditorInvoice"] = Token("invoices.read", "auditor"), ["RoleOnly"] = Token(role: "invoices.write"),
            ["PermissionOnly"] = Token("invoices.write"), ["WrongCase"] = Token("Order.Read")
        };
    }
    public void Dispose() => signer.Dispose();
}

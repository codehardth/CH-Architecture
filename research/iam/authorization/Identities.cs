using System.Security.Claims;
using System.Text.Json;
using Access;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Study;

public sealed record Input(string Issuer, JsonElement Jwks, Dictionary<string, string> Tokens)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        AllowDuplicateProperties = false, RespectNullableAnnotations = true, RespectRequiredConstructorParameters = true
    };

    // The local launcher provides the trust anchor. Requests cannot change issuer or keys.
    public TokenValidationParameters Validation()
    {
        var uri = new Uri(Issuer);
        if (uri.Host != "127.0.0.1" || uri.Scheme != "http" || uri.AbsolutePath != "/realms/ch-disc03")
            throw new InvalidDataException("Unknown test issuer");
        return new()
        {
            ValidIssuer = Issuer, ValidAudience = "ch-orders", ValidateAudience = true,
            ValidateIssuer = true, ValidateLifetime = true, ValidateIssuerSigningKey = true,
            RequireSignedTokens = true, ClockSkew = TimeSpan.Zero, ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            IssuerSigningKeys = new JsonWebKeySet(Jwks.GetRawText()).GetSigningKeys()
        };
    }

    // A repeated claim, such as a user attribute with two tenants, names no single value. It counts as
    // absent, so the caller is refused instead of failing the request.
    public static Caller? Extract(ClaimsIdentity principal)
    {
        string? One(string key) => principal.FindAll(key).ToArray() is [var only] ? only.Value : null;
        if (One("sub") is not { } subject || One("azp") is not { } client) return null;
        return new(subject, client, One("tenant"),
            principal.HasClaim("permission", "order.read"), principal.HasClaim("permission", "order.write"),
            One("scope")?.Split(' ').Contains("dispatch") == true);
    }

    public async Task<Caller?> Verify(string name)
    {
        if (name == "absent") return null;
        var result = await new JsonWebTokenHandler { MapInboundClaims = false }
            .ValidateTokenAsync(Tokens[name], Validation());
        if (name == "other-api" && result.Exception is SecurityTokenInvalidAudienceException) return null;
        if (!result.IsValid || name == "other-api") throw new InvalidDataException("Unexpected token result");
        var caller = Extract(result.ClaimsIdentity);
        if (caller?.Client != (Users.Contains(name) ? "portal" : name))
            throw new InvalidDataException("Wrong authorized party");
        return caller;
    }

    public static readonly string[] Users = ["alice", "bob", "cara", "reader", "unassigned"];
}

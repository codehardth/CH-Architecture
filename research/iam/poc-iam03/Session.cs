using System.Text.Json;
using Grants;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Probes;

public sealed record Packet(JsonElement Config, string? Issuer = null, JsonElement? Jwks = null,
    Dictionary<string, string>? Tokens = null)
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static Packet Read() => JsonSerializer.Deserialize<Packet>(Console.In.ReadToEnd(), Json)
        ?? throw new InvalidDataException();

    // The local launcher owns both issuer and keys. This packet is test input only.
    public TokenValidationParameters Parameters()
    {
        var uri = new Uri(Issuer!);
        if (uri.Scheme != "http" || uri.Host != "127.0.0.1" || uri.AbsolutePath != "/realms/ch-disc03")
            throw new InvalidDataException("Unexpected test issuer");
        return new()
        {
            ValidIssuer = Issuer, ValidAudience = "ch-orders",
            IssuerSigningKeys = new JsonWebKeySet(Jwks!.Value.GetRawText()).GetSigningKeys(),
            ValidateIssuer = true, ValidateAudience = true, ValidateIssuerSigningKey = true,
            ValidateLifetime = true, ClockSkew = TimeSpan.Zero, RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
        };
    }

    public async Task<Prediction> Validate(string client)
    {
        var handler = new JsonWebTokenHandler { MapInboundClaims = false };
        var result = await handler.ValidateTokenAsync(Tokens![client], Parameters());
        if (!result.IsValid)
        {
            if (result.Exception is SecurityTokenInvalidAudienceException) return new(false, [], []);
            throw new InvalidDataException("Unexpected token rejection");
        }
        var identity = result.ClaimsIdentity;
        if (identity.FindFirst("azp")?.Value != client) throw new InvalidDataException("Client mismatch");
        var claim = identity.FindFirst("orders_access");
        var nested = claim == null ? [] : JsonSerializer.Deserialize<JsonElement>(claim.Value)
            .GetProperty("roles").Deserialize<string[]>()!;
        return new(true, identity.FindAll("permission").Select(x => x.Value).Order(StringComparer.Ordinal).ToArray(),
            nested.Order(StringComparer.Ordinal).ToArray());
    }

    public static void Save(string path, string content, bool write)
    {
        content = content.ReplaceLineEndings("\n");
        if (write) File.WriteAllText(path, content);
        else if (File.ReadAllText(path).ReplaceLineEndings("\n") != content)
            throw new InvalidDataException("Evidence changed: " + path);
    }
}

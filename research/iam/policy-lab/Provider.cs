using System.Text.Json;

namespace Lab;

public sealed record Packet(string Issuer, JsonElement Jwks, Dictionary<string,string> Tokens, JsonElement[] Clients);
public sealed record Provider(string Name, string Issuer, JsonElement Jwks, Dictionary<string,string> Tokens);

public static class Known
{
    public static readonly string[] All = ["signed", "reader", "writer", "approver", "south", "missing",
        "invalid", "other", "alias", "portal"];
}

namespace Probes;

// Each setting in Packet.Parameters must reject something.
public static class TokenControls
{
    private const string Client = "probe-read";

    public static async Task<int> Run()
    {
        using var forged = new ForgedTokens();
        var jwks = forged.Jwks;

        async Task<string> Outcome(string token)
        {
            try
            {
                var result = await new Packet(default, ForgedTokens.Issuer, jwks, new() { [Client] = token }).Validate(Client);
                return result.Accepted ? string.Join(",", result.Permissions) : "Rejected";
            }
            catch (InvalidDataException e)
            {
                return e.Message;
            }
        }

        (string Name, string Token, string Expected)[] cases = [
            ("valid", forged.Create(Client), "order.read"),
            ("audience", forged.Create(Client, audience: "ch-billing"), "Rejected"),
            ("client", forged.Create("probe-write"), "Client mismatch"),
            .. forged.Refused(Client).Select(x => (x.Name, x.Token, "Unexpected token rejection"))
        ];
        foreach (var (name, token, expected) in cases)
            if (await Outcome(token) != expected) throw new InvalidDataException("Token control " + name);
        return cases.Length;
    }
}

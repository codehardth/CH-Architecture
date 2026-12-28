using AuthorizationCoverage;
using Microsoft.IdentityModel.Tokens;
using System.Text.Json;

public static class KeycloakProbe
{
    // The shared IAM01 launcher sends its two tokens under the original packet field names.
    public static async Task<int> Verify()
    {
        try
        {
            using var packet = await JsonDocument.ParseAsync(Console.OpenStandardInput());
            var input = packet.RootElement;
            var keys = new JsonWebKeySet(input.GetProperty("jwks").GetRawText()).GetSigningKeys().ToArray();
            var reader = input.GetProperty("orders").GetString();
            var writer = input.GetProperty("other").GetString();
            foreach (var corrected in new[] { false, true })
            {
                await using var app = new Sample(input.GetProperty("issuer").GetString()!, keys, true, corrected);
                foreach (var method in new[] { "GET", "POST" })
                {
                    var absent = await app.Send(method, "/api/orders", null);
                    var read = await app.Send(method, "/api/orders", reader);
                    var write = await app.Send(method, "/api/orders", writer);
                    Console.WriteLine($"Keycloak {method} /api/orders corrected={corrected} | none {absent} | reader {read} | writer {write}");
                    if (absent != 401 || read != (method == "POST" && corrected ? 403 : 200) ||
                        write != (method == "GET" ? 403 : 200)) return 2;
                }
            }
            return 0;
        }
        catch (Exception)
        {
            Console.Error.WriteLine("Keycloak fixture failed. Token details withheld.");
            return 2;
        }
    }
}

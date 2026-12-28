using AuthenticationBoundary;
using Microsoft.IdentityModel.Tokens;
using System.Text.Json;

public static class KeycloakProbe
{
    // Test-only stdin supplied by the disposable realm script.
    public static async Task<int> Verify()
    {
        try
        {
            using var packet = await JsonDocument.ParseAsync(Console.OpenStandardInput());
            var input = packet.RootElement;
            var keys = new JsonWebKeySet(input.GetProperty("jwks").GetRawText()).GetSigningKeys().ToArray();
            await using var app = new Sample(input.GetProperty("issuer").GetString()!, keys, true);
            var report = await app.Inspect();
            foreach (var (path, scheme) in new[] { ("/orders/list", "RealmJwt"), ("/billing", "BillingJwt") })
            {
                var result = report.Endpoints.Single(x => x.Route.Endpoint == "GET " + path);
                var absent = await app.Send(path, null);
                var orders = await app.Send(path, input.GetProperty("orders").GetString());
                var billing = await app.Send(path, input.GetProperty("other").GetString());
                Console.WriteLine($"Keycloak {path} | no token {absent} | orders {orders} | billing {billing}");
                if (result.Verdict != Verdict.Configured || result.Route.Schemes.Single().Name != scheme ||
                    absent != 401 || orders != (path == "/billing" ? 401 : 200) ||
                    billing != (path == "/billing" ? 200 : 401)) return 2;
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

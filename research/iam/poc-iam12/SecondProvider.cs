using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace Lab;

public sealed class Clients(DbContextOptions<Clients> options) : DbContext(options);

public static class SecondProvider
{
    // Independent registrations. This installation exposes scopes and staff attributes.
    private static readonly Dictionary<string, string?> Grants = new()
    {
        ["signed"] = null, ["reader"] = "order.read", ["writer"] = "order.write",
        ["approver"] = "order.approve", ["south"] = "order.approve", ["missing"] = "order.approve",
        ["invalid"] = "order.approve", ["other"] = "order.read", ["alias"] = null,
        ["partial"] = "order.approve", ["broader"] = "order.read order.write"
    };

    public static async Task<Provider> Issue()
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var store = Guid.NewGuid().ToString("N");
        builder.Services.AddDbContext<Clients>(o => { o.UseInMemoryDatabase(store); o.UseOpenIddict(); });
        builder.Services.AddAuthentication();
        builder.Services.AddOpenIddict()
            .AddCore(o => o.UseEntityFrameworkCore().UseDbContext<Clients>())
            .AddServer(o =>
            {
                o.SetTokenEndpointUris("/connect/token");
                o.AllowClientCredentialsFlow();
                o.AddEphemeralSigningKey().AddEphemeralEncryptionKey().DisableAccessTokenEncryption();
                // Temporary HTTP loopback fixture with generated credentials.
                o.UseAspNetCore().DisableTransportSecurityRequirement().EnableTokenEndpointPassthrough();
            });
        await using var server = builder.Build();
        server.UseAuthentication();
        server.MapPost("/connect/token", (HttpContext ctx) =>
        {
            var request = ctx.GetOpenIddictServerRequest() ?? throw new InvalidOperationException();
            var client = request.ClientId!;
            if (!request.IsClientCredentialsGrantType() || !Grants.TryGetValue(client, out var grant))
                return Results.BadRequest();
            var identity = new ClaimsIdentity("fixture");
            identity.SetClaim(Claims.Subject, client);
            identity.SetResources(client == "other" ? "billing" : "orders");
            if (grant != null) identity.SetScopes(grant.Split(' '));
            // The two controlled variants keep the baseline employee identity.
            identity.SetClaim("employee_id", client switch
            {
                "partial" => "approver", "broader" => "reader", _ => client
            });
            identity.SetClaim("org", client == "south" ? "south" : "north");
            if (client is not ("partial" or "missing")) identity.SetClaim("unit", "shipping");
            identity.SetClaim("cap", client == "invalid" ? "bad" : "10000");
            if (client == "alias") identity.SetClaim("permission", "order.read");
            identity.SetDestinations(_ => [Destinations.AccessToken]);
            return Results.SignIn(new ClaimsPrincipal(identity),
                authenticationScheme: OpenIddictServerAspNetCoreDefaults.AuthenticationScheme);
        });
        await server.StartAsync();
        try
        {
            await using var scope = server.Services.CreateAsyncScope();
            var manager = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false })
                { BaseAddress = new Uri(server.Urls.Single()) };
            var doc = JsonSerializer.Deserialize<JsonElement>(await http.GetStringAsync("/.well-known/openid-configuration"));
            var authority = doc.GetProperty("issuer").GetString()!;
            var keys = new Uri(doc.GetProperty("jwks_uri").GetString()!);
            if (authority != http.BaseAddress.AbsoluteUri || keys.GetLeftPart(UriPartial.Authority) != http.BaseAddress.GetLeftPart(UriPartial.Authority))
                throw new InvalidDataException("Unexpected local authority");
            var jwks = JsonSerializer.Deserialize<JsonElement>(await http.GetStringAsync(keys));
            var tokens = new Dictionary<string, string>();
            foreach (var id in Grants.Keys)
            {
                var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                await manager.CreateAsync(new OpenIddictApplicationDescriptor
                {
                    ClientId = id, ClientSecret = secret,
                    Permissions = { Permissions.Endpoints.Token, Permissions.GrantTypes.ClientCredentials }
                });
                using var body = new FormUrlEncodedContent(new Dictionary<string,string>
                {
                    ["grant_type"] = "client_credentials", ["client_id"] = id, ["client_secret"] = secret
                });
                using var result = await http.PostAsync("/connect/token", body);
                result.EnsureSuccessStatusCode();
                var data = JsonSerializer.Deserialize<JsonElement>(await result.Content.ReadAsStringAsync());
                tokens.Add(id, data.GetProperty("access_token").GetString()!);
            }
            return new("OpenIddict", authority, jwks, tokens);
        }
        finally { await server.StopAsync(); }
    }
}

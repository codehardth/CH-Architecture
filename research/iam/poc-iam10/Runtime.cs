using System.Collections.Concurrent;
using System.Globalization;
using System.Net.Http.Headers;
using System.Security.Claims;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using Policy;

namespace Lab;

public sealed record Receipt(int Status, bool Challenge, int Calls, string Reason);
public sealed record Probe(string Actor, string Action, int Expected);

public sealed class Runtime(WebApplication app, ConcurrentDictionary<Guid, int> calls,
    ConcurrentDictionary<Guid, string> reasons) : IAsyncDisposable
{
    private readonly HttpClient http = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { BaseAddress = new Uri(app.Urls.Single()) };

    public static async Task<Runtime> Start(Provider[] providers, Case[] cases)
    {
        var builder = WebApplication.CreateBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        var auth = builder.Services.AddAuthentication();
        var policies = builder.Services.AddAuthorizationBuilder();
        var calls = new ConcurrentDictionary<Guid, int>();
        var reasons = new ConcurrentDictionary<Guid, string>();
        foreach (var provider in providers)
        {
            var issuer = new Uri(provider.Issuer);
            if (issuer.Host != "127.0.0.1" || issuer.Scheme != "http" ||
                issuer.AbsolutePath != (provider.Name == "Keycloak" ? "/realms/ch-disc03" : "/"))
                throw new InvalidDataException("Unexpected fixture issuer");
            var keys = new JsonWebKeySet(provider.Jwks.GetRawText()).GetSigningKeys();
            auth.AddJwtBearer(provider.Name, o =>
            {
                o.MapInboundClaims = false;
                o.IncludeErrorDetails = false;
                o.TokenValidationParameters = new()
                {
                    ValidIssuer = provider.Issuer, ValidAudience = "orders", IssuerSigningKeys = keys,
                    ValidateIssuerSigningKey = true, ValidateLifetime = true, ClockSkew = TimeSpan.Zero,
                    ValidateAudience = true, ValidateIssuer = true, RequireSignedTokens = true,
                    ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
                    ValidTypes = provider.Name == "Keycloak" ? ["JWT"] : ["at+jwt"]
                };
            });
            foreach (var action in new[] { "read", "write", "approve", "login" })
                policies.AddPolicy(provider.Name + action, p => p.AddAuthenticationSchemes(provider.Name)
                    .RequireAuthenticatedUser().RequireAssertion(context =>
                    {
                        if (context.Resource is not HttpContext ctx || context.User.Identity?.IsAuthenticated != true)
                            return false;
                        var id = Guid.Parse(ctx.Request.RouteValues["id"]!.ToString()!);
                        var name = ctx.Request.RouteValues["caseName"]!.ToString()!;
                        var evidence = Adapters.Extract(provider.Name, context.User);
                        var reason = action == "login" ? "Allow" :
                            !evidence.Permissions.Contains("order." + action) ? "Permission" :
                            action == "approve" ? Decide(evidence.Actor, cases.Single(x => x.Name == name)) : "Allow";
                        reasons[id] = reason;
                        return reason == "Allow";
                    }));
        }
        var host = builder.Build();
        host.UseAuthentication();
        host.UseAuthorization();
        foreach (var provider in providers)
        foreach (var action in new[] { "read", "write", "approve", "login" })
        {
            host.MapMethods($"/{provider.Name}/{action}/{{caseName}}/{{id:guid}}",
                [action == "read" ? "GET" : "POST"], (Guid id) =>
                {
                    calls.AddOrUpdate(id, 1, (_, n) => n + 1);
                    return Results.Ok();
                }).RequireAuthorization(provider.Name + action);
        }
        await host.StartAsync();
        return new(host, calls, reasons);
    }

    private static string Decide(Actor actor, Case test) =>
        Approval.Decide(actor, test.Resource, test.Environment);

    public async Task<Receipt> Request(string provider, string? token, string action, string name = "ordinary")
    {
        var id = Guid.NewGuid();
        using var req = new HttpRequestMessage(action == "read" ? HttpMethod.Get : HttpMethod.Post,
            $"/{provider}/{action}/{name}/{id}");
        if (token != null) req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        req.Headers.Add("X-Tenant", "north");
        req.Headers.Add("X-Limit", "999999");
        req.Headers.Add("X-Permission", "order.approve");
        using var result = await http.SendAsync(req);
        var status = (int)result.StatusCode;
        calls.TryRemove(id, out var effects);
        reasons.TryRemove(id, out var reason);
        return new(status, result.Headers.WwwAuthenticate.Any(x => x.Scheme == "Bearer"),
            effects, reason ?? (status == 401 ? "Challenge" : "Unknown"));
    }

    public async ValueTask DisposeAsync()
    {
        http.Dispose();
        await app.StopAsync();
        await app.DisposeAsync();
    }
}

public sealed record Evidence(Actor Actor, string[] Permissions);

public static class Adapters
{
    public static Evidence Extract(string provider, ClaimsPrincipal user)
    {
        string? One(string claim)
        {
            var values = user.FindAll(claim).ToArray();
            return values.Length == 1 ? values[0].Value : null;
        }
        var kc = provider == "Keycloak";
        var permissions = kc ? user.FindAll("permission").Select(x => x.Value).ToArray()
            : One("scope")?.Split(' ', StringSplitOptions.RemoveEmptyEntries) ?? [];
        long? limit = long.TryParse(One(kc ? "limit_minor" : "cap"), NumberStyles.None,
            CultureInfo.InvariantCulture, out var cap) ? cap : null;
        return new(new(One(kc ? "employee" : "employee_id"), One(kc ? "tenant" : "org"),
            One(kc ? "department" : "unit"), limit), permissions);
    }
}

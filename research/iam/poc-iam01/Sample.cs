using AuthenticationBoundary.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

[ApiController, Route("profile"), Authorize]
public sealed class ProfileController : ControllerBase
{
    [HttpGet]
    public IActionResult Profile() => Ok();
}

// Application registration, independent of the inspector. All HTTP processing stays in memory.
public sealed class Sample : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly RequestDelegate pipeline;

    public Sample(string issuer, SecurityKey[] keys, bool fallback)
    {
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(ProfileController).Assembly);
        void Configure(JwtBearerOptions options, string audience)
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new()
            {
                IssuerSigningKeys = keys, ValidateIssuerSigningKey = true, RequireSignedTokens = true,
                ValidIssuer = issuer, ValidateIssuer = true, ValidAudience = audience, ValidateAudience = true,
                RequireExpirationTime = true, ValidateLifetime = true, ClockSkew = TimeSpan.FromSeconds(30),
                ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
            };
        }
        builder.Services.AddAuthentication("RealmJwt")
            .AddJwtBearer("RealmJwt", options => Configure(options, "ch-orders"))
            .AddJwtBearer("BillingJwt", options => Configure(options, "ch-billing"));
        builder.Services.AddAuthorization(options =>
        {
            options.AddPolicy("billing", policy => policy.AddAuthenticationSchemes("BillingJwt").RequireAuthenticatedUser());
            options.AddPolicy("staff", policy => policy.RequireAuthenticatedUser().RequireClaim("staff"));
            if (fallback) options.FallbackPolicy = options.DefaultPolicy;
        });
        app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (context, next) =>
        {
            context.Items[typeof(Sample)] = context.User.Identities.Any(x => x.IsAuthenticated);
            await next(context);
        });
        app.MapControllers();
        var group = app.MapGroup("/orders").RequireAuthorization();
        group.MapGet("/list", Orders);
        group.MapGet("/status", Health).AllowAnonymous();
        app.MapGet("/billing", Billing).RequireAuthorization("billing");
        app.MapGet("/audit", Audit).RequireAuthorization("staff");
        app.MapGet("/info", Info);
        app.UseEndpoints(_ => { });
        pipeline = ((IApplicationBuilder)app).Build();
    }

    public Task<Report> Inspect() => Inspector.InspectAsync(app);

    public async Task<int> Send(string path, string? token)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = "GET";
        context.Request.Path = path;
        if (token != null) context.Request.Headers.Authorization = "Bearer " + token;
        await pipeline(context);
        if (context.GetEndpoint() is not RouteEndpoint route ||
            "/" + route.RoutePattern.RawText?.TrimStart('/') != path)
            throw new InvalidOperationException("Unexpected route");
        var status = context.Response.StatusCode;
        if (context.Items.ContainsKey(typeof(Sample)) != (status == 200))
            throw new InvalidOperationException("Unexpected middleware execution");
        return status;
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();
    private static string Orders() => "orders";
    private static string Health() => "ok";
    private static string Billing() => "billing";
    private static string Audit() => "audit";
    private static string Info() => "info";
}

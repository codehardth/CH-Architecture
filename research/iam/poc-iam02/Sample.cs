using AuthorizationCoverage;
using AuthorizationCoverage.AspNetCore;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;

[ApiController, Route("api/invoices"), Authorize]
public sealed class InvoicesController : ControllerBase
{
    [HttpGet, Authorize("invoices.read"), Authorize(Roles = "manager,auditor")]
    public IActionResult Get() => Ok();

    [HttpPost, Authorize(Roles = "invoices.write")]
    public IActionResult Post() => Ok();
}

public sealed class Sample : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly RequestDelegate pipeline;

    public Sample(string issuer, SecurityKey[] keys, bool fallback, bool corrected = false,
        Action<IServiceCollection>? extra = null)
    {
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(InvoicesController).Assembly);
        builder.Services.AddAuthentication("Api").AddJwtBearer("Api", options =>
        {
            options.MapInboundClaims = false;
            options.TokenValidationParameters = new()
            {
                IssuerSigningKeys = keys, ValidateIssuerSigningKey = true, RequireSignedTokens = true,
                ValidIssuer = issuer, ValidateIssuer = true, ValidAudience = "ch-orders", ValidateAudience = true,
                RequireExpirationTime = true, ValidateLifetime = true, RoleClaimType = "role",
                ClockSkew = TimeSpan.FromSeconds(30), ValidAlgorithms = [SecurityAlgorithms.RsaSha256]
            };
        });
        builder.Services.AddAuthorization(options =>
        {
            if (fallback) options.FallbackPolicy = options.DefaultPolicy;
            options.AddPolicy("order.read", p => p.RequireClaim("permission", "order.read"));
            options.AddPolicy("order.write", p =>
            {
                // The deliberately broad fixture and its correction share the same policy name.
                if (corrected) p.RequireClaim("permission", "order.write");
                else p.RequireClaim("permission", "order.write", "order.read");
            });
            options.AddPolicy("invoices.read", p => p.RequireClaim("permission", "invoices.read"));
            options.AddPolicy("reports.read", p => p.RequireAuthenticatedUser());
            options.AddPolicy("presence", p => p.RequireAuthenticatedUser().RequireClaim("permission"));
            options.AddPolicy("context", p => p.RequireAuthenticatedUser()
                .RequireAssertion(c => c.User.HasClaim("department", "ops")));
        });
        extra?.Invoke(builder.Services);
        app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (context, next) =>
        {
            context.Items[typeof(Sample)] = true;
            await next(context);
        });
        app.MapControllers();
        var group = app.MapGroup("/api").RequireAuthorization();
        group.MapGet("/orders", Read).RequireAuthorization("order.read");
        group.MapPost("/orders", Create).RequireAuthorization("order.write");
        group.MapGet("/orders/status", Status).RequireAuthorization("order.read").AllowAnonymous();
        app.MapGet("/api/reports", Reports).RequireAuthorization("reports.read");
        app.MapGet("/api/notes", Notes).RequireAuthorization("presence");
        app.MapGet("/api/other", Other).RequireAuthorization("context");
        app.MapGet("/api/info", Info);
        app.UseEndpoints(_ => { });
        pipeline = ((IApplicationBuilder)app).Build();
    }

    public Task<Snapshot> Discover() => Inspector.DiscoverAsync(app);

    public async Task<int> Send(string method, string path, string? token)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = method;
        context.Request.Path = path;
        if (token != null) context.Request.Headers.Authorization = "Bearer " + token;
        await pipeline(context);
        if (context.GetEndpoint() is not RouteEndpoint selected ||
            "/" + selected.RoutePattern.RawText?.TrimStart('/') != path ||
            context.Items.ContainsKey(typeof(Sample)) != (context.Response.StatusCode == 200))
            throw new InvalidOperationException("Unexpected request pipeline");
        return context.Response.StatusCode;
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();
    private static string Read() => "read";
    private static string Create() => "created";
    private static string Status() => "available";
    private static string Reports() => "reports";
    private static string Notes() => "notes";
    private static string Other() => "other";
    private static string Info() => "info";
}

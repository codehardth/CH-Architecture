using Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Sample;
using System.Security.Claims;
using System.Text.Encodings.Web;

public sealed class FixtureAuthentication(IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory log, UrlEncoder encoder) : AuthenticationHandler<AuthenticationSchemeOptions>(options, log, encoder)
{
    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (Context.Items[typeof(FixtureAuthentication)] is not string[] grants)
            return Task.FromResult(AuthenticateResult.NoResult());
        var identity = new ClaimsIdentity(grants.Select(g => new Claim(g, "yes")), Scheme.Name);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return Task.FromResult(AuthenticateResult.Success(ticket));
    }
}

public sealed class Harness : IAsyncDisposable
{
    private readonly WebApplication app;
    private readonly RequestDelegate pipeline;
    public IAuthorizationPolicyProvider Provider => app.Services.GetRequiredService<IAuthorizationPolicyProvider>();
    public Endpoint[] Routes => ((IEndpointRouteBuilder)app).DataSources.SelectMany(s => s.Endpoints).ToArray();

    public Harness(bool fallback)
    {
        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.Logging.ClearProviders();
        builder.Services.AddControllers().AddApplicationPart(typeof(InvoicesController).Assembly);
        builder.Services.AddAuthentication("fixture")
            .AddScheme<AuthenticationSchemeOptions, FixtureAuthentication>("fixture", _ => { });
        builder.Services.AddAuthorization(o => AppRoutes.Configure(o, fallback));
        app = builder.Build();
        app.UseRouting();
        app.UseAuthentication();
        app.UseAuthorization();
        app.Use(async (context, next) =>
        {
            context.Items[typeof(Harness)] = true;
            await next(context);
        });
        AppRoutes.Map(app);
        app.UseEndpoints(_ => { });
        pipeline = ((IApplicationBuilder)app).Build();
    }

    public async Task<int> Send(Observation route, string[]? grants)
    {
        await using var scope = app.Services.CreateAsyncScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Method = route.Method;
        context.Request.Path = route.Pattern.Replace("{id:int}", "42", StringComparison.Ordinal);
        context.Items[typeof(FixtureAuthentication)] = grants;
        await pipeline(context);
        if (context.GetEndpoint() is not RouteEndpoint selected ||
            "/" + selected.RoutePattern.RawText?.TrimStart('/') != route.Pattern)
            throw new InvalidOperationException($"Unexpected routing for {route.Key}");
        if (context.Items.ContainsKey(typeof(Harness)) != (context.Response.StatusCode == 200))
            throw new InvalidOperationException($"Authorization pipeline mismatch for {route.Key}");
        return context.Response.StatusCode;
    }

    public ValueTask DisposeAsync() => app.DisposeAsync();
}

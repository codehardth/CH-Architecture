using AuthenticationBoundary;
using AuthenticationBoundary.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Policy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using System.Security.Claims;
using static AuthenticationBoundary.Verdict;

// Each case is a separate app with one protected route. A request without a token shows whether the
// registration matters, so a finding is never based on the inspector alone.
public static class Bypasses
{
    private static string Read() => "ok";

    public static async Task<Control[]> Run(SecurityKey[] keys)
    {
        var tests = new List<Control>();
        async Task Case(string name, Verdict verdict, string? code, int? anonymous,
            Action<IServiceCollection>? services = null, Action<JwtBearerOptions>? jwt = null,
            Func<WebApplication, IEndpointConventionBuilder>? map = null, string environment = "Production")
        {
            var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = environment });
            builder.Logging.ClearProviders();
            builder.Services.AddAuthentication("api").AddJwtBearer("api", options =>
            {
                options.TokenValidationParameters = new()
                {
                    ValidIssuer = Tokens.Issuer, ValidAudience = "ch-orders",
                    IssuerSigningKeys = keys, ValidateIssuerSigningKey = true
                };
                jwt?.Invoke(options);
            });
            builder.Services.AddAuthorization();
            services?.Invoke(builder.Services);
            await using var app = builder.Build();
            app.UseRouting();
            app.UseAuthentication();
            app.UseAuthorization();
            (map == null ? app.MapGet("/data", Read) : map(app)).RequireAuthorization();
            app.UseEndpoints(_ => { });

            var report = await Inspector.InspectAsync(app);
            var codes = report.Issues.Concat(report.Endpoints.SelectMany(e => e.Findings).Select(f => f.Code)).ToArray();
            if (report.Verdict != verdict || !codes.SequenceEqual(code == null ? [] : [code]))
                throw new InvalidOperationException($"Unexpected result for {name}: {report.Verdict} {string.Join(", ", codes)}");
            var evidence = code ?? "No findings";
            if (anonymous is { } expected)
            {
                await using var scope = app.Services.CreateAsyncScope();
                var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
                context.Request.Method = "GET";
                context.Request.Path = "/data";
                await ((IApplicationBuilder)app).Build()(context);
                if (context.Response.StatusCode != expected)
                    throw new InvalidOperationException($"{name} returned {context.Response.StatusCode}");
                evidence += $", {expected} without a token";
            }
            tests.Add(new(name, verdict, evidence));
        }

        await Case("Handler that approves every requirement", Review, "BroadAuthorizationHandler", 200,
            s => s.AddSingleton<IAuthorizationHandler, ApproveAll>());
        await Case("Typed handler that overrides the entry point", Review, "BroadAuthorizationHandler", 200,
            s => s.AddSingleton<IAuthorizationHandler, Widened>());
        await Case("Handler typed to any requirement", Review, "BroadAuthorizationHandler", 200,
            s => s.AddSingleton<IAuthorizationHandler, AnyRequirement>());
        await Case("Handler for one application requirement", Configured, null, 401,
            s => s.AddSingleton<IAuthorizationHandler, Ordinary>());
        await Case("Replaced policy evaluator", Review, "ReplacedSecurityService", 200,
            s => s.AddTransient<IPolicyEvaluator, Evaluator>());
        await Case("Replaced authorization service", Review, "ReplacedSecurityService", 200,
            s => s.AddTransient<IAuthorizationService, Authorizer>());
        await Case("Replaced authorization result handler", Review, "ReplacedSecurityService", 200,
            s => s.AddSingleton<IAuthorizationMiddlewareResultHandler, IgnoreResult>());
        await Case("Replaced authentication service", Review, "ReplacedSecurityService", 200,
            s => s.AddScoped<IAuthenticationService, Impersonate>(), environment: "Development");
        await Case("Replaced scheme provider", Review, "ReplacedSecurityService", 401,
            s => s.AddSingleton<IAuthenticationSchemeProvider, Schemes>());
        await Case("Security service that cannot be created", Review, "UnresolvedSecurityService", null,
            s => s.AddSingleton<IAuthorizationHandler>(_ => throw new FormatException("canary")));

        await Case("Lambda handler", Configured, null, 401, map: a => a.MapGet("/data", () => "ok"));
        await Case("Health check without a handler method", Configured, null, 401,
            s => s.AddHealthChecks(), map: a => a.MapHealthChecks("/data"));
        await Case("Route open to every method", Configured, null, 401, map: a => a.Map("/data", Read));

        await Case("Custom algorithm check", Review, "CustomValidation", 401,
            jwt: o => o.TokenValidationParameters.AlgorithmValidator = (_, _, _, _) => true);
        await Case("Custom token type check", Review, "CustomValidation", 401,
            jwt: o => o.TokenValidationParameters.TypeValidator = (type, _, _) => type);
        await Case("Custom replay check", Review, "CustomValidation", 401,
            jwt: o => o.TokenValidationParameters.TokenReplayValidator = (_, _, _) => true);
        await Case("Options that throw an unexpected exception", CheckFailed, "InvalidOptions", null,
            jwt: _ => throw new FormatException("canary"));
        await Case("Metadata client that accepts any certificate", Review, "CustomMetadataClient", null, jwt: o =>
        {
            o.Authority = Tokens.Issuer;
            o.BackchannelHttpHandler = new HttpClientHandler
                { ServerCertificateCustomValidationCallback = HttpClientHandler.DangerousAcceptAnyServerCertificateValidator };
        });
        await Case("Own metadata manager over HTTPS", Review, "CustomMetadataClient", null,
            jwt: o => o.ConfigurationManager = Manager("https://login.example.invalid/metadata"));
        return tests.ToArray();
    }

    // An application can supply its own manager. Its address may differ from the one in the options.
    public static ConfigurationManager<OpenIdConnectConfiguration> Manager(string address) =>
        new(address, new OpenIdConnectConfigurationRetriever(), new HttpDocumentRetriever { RequireHttps = false });

    private sealed record Requirement : IAuthorizationRequirement;

    private sealed class ApproveAll : IAuthorizationHandler
    {
        public Task HandleAsync(AuthorizationHandlerContext context)
        {
            foreach (var requirement in context.PendingRequirements.ToArray()) context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    private sealed class Widened : AuthorizationHandler<Requirement>
    {
        public override Task HandleAsync(AuthorizationHandlerContext context) => new ApproveAll().HandleAsync(context);
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, Requirement requirement) =>
            Task.CompletedTask;
    }

    private sealed class AnyRequirement : AuthorizationHandler<IAuthorizationRequirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, IAuthorizationRequirement requirement)
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    private sealed class Ordinary : AuthorizationHandler<Requirement>
    {
        protected override Task HandleRequirementAsync(AuthorizationHandlerContext context, Requirement requirement)
        {
            context.Succeed(requirement);
            return Task.CompletedTask;
        }
    }

    private sealed class Evaluator(IAuthorizationService service) : PolicyEvaluator(service)
    {
        public override Task<PolicyAuthorizationResult> AuthorizeAsync(AuthorizationPolicy policy,
            AuthenticateResult result, HttpContext context, object? resource) => Task.FromResult(PolicyAuthorizationResult.Success());
    }

    private sealed class Authorizer : IAuthorizationService
    {
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource,
            IEnumerable<IAuthorizationRequirement> requirements) => Task.FromResult(AuthorizationResult.Success());
        public Task<AuthorizationResult> AuthorizeAsync(ClaimsPrincipal user, object? resource, string policyName) =>
            Task.FromResult(AuthorizationResult.Success());
    }

    private sealed class IgnoreResult : IAuthorizationMiddlewareResultHandler
    {
        public Task HandleAsync(RequestDelegate next, HttpContext context, AuthorizationPolicy policy,
            PolicyAuthorizationResult authorizeResult) => next(context);
    }

    private sealed class Impersonate(IAuthenticationSchemeProvider schemes, IAuthenticationHandlerProvider handlers,
        IClaimsTransformation transform, IOptions<AuthenticationOptions> options)
        : AuthenticationService(schemes, handlers, transform, options)
    {
        public override Task<AuthenticateResult> AuthenticateAsync(HttpContext context, string? scheme) =>
            Task.FromResult(AuthenticateResult.Success(new(new(new ClaimsIdentity("synthetic")), "api")));
    }

    private sealed class Schemes(IOptions<AuthenticationOptions> options) : AuthenticationSchemeProvider(options);
}

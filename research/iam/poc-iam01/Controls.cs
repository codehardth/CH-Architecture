using AuthenticationBoundary;
using AuthenticationBoundary.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.Tokens;
using static AuthenticationBoundary.Verdict;

public sealed record Control(string Test, Verdict Verdict, string Code);

public static class Controls
{
    private static string HandlerMethod() => "ok";

    public static async Task<Control[]> Run(Route basis, SecurityKey[] keys)
    {
        var tests = new List<Control>();
        void Check(string name, Result result, Verdict verdict, string issue)
        {
            if (result.Verdict != verdict || !result.Findings.Any(f => f.Code == issue))
                throw new InvalidOperationException($"Unexpected result for {name}");
            tests.Add(new(name, verdict, issue));
        }

        // Mutate only the discovered value, never the validation settings of the running app.
        var scheme = basis.Schemes.Single();
        var jwt = scheme.Jwt!;
        void Change(JwtChecks value, Verdict verdict, string code)
        {
            var altered = basis with { Schemes = [scheme with { Jwt = value }] };
            Check("Core " + code, Boundary.Evaluate(altered), verdict, code);
        }
        Change(jwt with { RequireSignedTokens = false }, Block, "SignedTokenNotRequired");
        Change(jwt with { ValidateSigningKey = false }, Review, "SigningKeyValidationOff");
        Change(jwt with { KeySource = false }, Review, "KeySourceUnknown");
        Change(jwt with { ValidateIssuer = false }, Block, "IssuerValidationOff");
        Change(jwt with { IssuerSource = false }, Review, "IssuerUnknown");
        Change(jwt with { ValidateAudience = false }, Block, "AudienceValidationOff");
        Change(jwt with { RequireAudience = false }, Block, "AudienceNotRequired");
        Change(jwt with { AudienceSource = false }, Review, "AudienceUnknown");
        Change(jwt with { ValidateLifetime = false }, Block, "LifetimeValidationOff");
        Change(jwt with { RequireExpiration = false }, Block, "ExpirationNotRequired");
        Change(jwt with { ClockSkewSeconds = 301 }, Review, "LongClockSkew");
        Change(jwt with { UsesMetadata = true, SecureMetadata = false }, Block, "InsecureMetadata");
        Change(jwt with { UsesMetadata = true, SecureMetadata = true, CustomMetadata = true }, Review, "CustomMetadataClient");
        var mixed = scheme with { Jwt = jwt with { ValidateIssuer = false, KeySource = false } };
        Check("Block takes precedence over review", Boundary.Evaluate(basis with { Schemes = [mixed] }),
            Block, "IssuerValidationOff");
        Check("Unresolvable authentication scheme", Boundary.Evaluate(basis with { Schemes = [] }), Review, "NoAuthenticateScheme");
        if (Boundary.Evaluate(basis).Verdict != Configured) throw new InvalidOperationException("Input mutation");
        if (Boundary.Evaluate(basis with { Schemes = [scheme with { Jwt = jwt with { ClockSkewSeconds = 300 } }] }).Verdict != Configured)
            throw new InvalidOperationException("Framework clock skew needs no review");

        var builder = WebApplication.CreateBuilder(Array.Empty<string>());
        builder.Logging.ClearProviders();
        builder.Services.AddAuthentication(options =>
        {
            options.DefaultAuthenticateScheme = "api";
            options.DefaultChallengeScheme = "browser";
        })
        .AddCookie("browser")
        .AddJwtBearer("api", options =>
        {
            options.TokenValidationParameters = new()
            {
                ValidIssuer = Tokens.Issuer, ValidAudience = "ch-orders",
                IssuerSigningKeys = keys, ValidateIssuerSigningKey = true
            };
        })
        .AddJwtBearer("no-audience", options =>
        {
            options.TokenValidationParameters.ValidIssuer = Tokens.Issuer;
            options.TokenValidationParameters.IssuerSigningKeys = keys;
            options.TokenValidationParameters.ValidateIssuerSigningKey = true;
        })
        .AddJwtBearer("forwarded", o => o.ForwardAuthenticate = "browser")
        .AddJwtBearer("custom", o => o.Events.OnTokenValidated = _ => Task.CompletedTask)
        .AddJwtBearer("metadata", o =>
        {
            o.Authority = Tokens.Issuer;
            o.Audience = "ch-orders";
            o.TokenValidationParameters.ValidateIssuerSigningKey = true;
        })
        .AddJwtBearer("http-manager", o =>
        {
            o.MetadataAddress = "https://login.example.invalid/metadata";
            o.Audience = "ch-orders";
            o.TokenValidationParameters.ValidateIssuerSigningKey = true;
            o.ConfigurationManager = Bypasses.Manager("http://login.example.invalid/metadata");
        });
        builder.Services.AddAuthorization(o =>
        {
            o.AddPolicy("both", p => p.AddAuthenticationSchemes("api", "browser").RequireAuthenticatedUser());
            o.AddPolicy("claim", p => p.RequireClaim("staff"));
        });
        await using var app = builder.Build();
        if ((await Inspector.InspectAsync(app)) is not { Verdict: Review, Issues: ["EmptyInventory"] })
            throw new InvalidOperationException("Empty inventory accepted");
        tests.Add(new("No endpoints mapped", Review, "EmptyInventory"));

        app.MapGet("/normal", HandlerMethod).RequireAuthorization();
        app.MapGet("/missing", HandlerMethod).RequireAuthorization("no-such-policy");
        app.MapGet("/both", HandlerMethod).RequireAuthorization("both");
        app.MapGet("/claim", HandlerMethod).RequireAuthorization("claim");
        app.MapGet("/inline", HandlerMethod).RequireAuthorization(new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
        foreach (var name in new[] { "browser", "missing-scheme", "no-audience", "custom", "forwarded", "metadata", "http-manager" })
            app.MapGet("/" + name, HandlerMethod).RequireAuthorization(new AuthorizeAttribute { AuthenticationSchemes = name });
        var report = await Inspector.InspectAsync(app);
        Result At(string name) => report.Endpoints.Single(r => r.Route.Endpoint == "GET /" + name);
        Check("Named policy missing", At("missing"), CheckFailed, "MissingPolicy");
        Check("Explicit scheme missing", At("missing-scheme"), CheckFailed, "MissingScheme");
        Check("Policy selects two schemes", At("both"), Review, "MultipleSchemes");
        Check("JWT handler without audience", At("no-audience"), Review, "AudienceUnknown");
        Check("Cookie handler", At("browser"), Review, "UnverifiedHandler");
        Check("Forwarded handler", At("forwarded"), Review, "ForwardedScheme");
        Check("JWT event callback", At("custom"), Review, "CustomValidation");
        Check("Manager reads metadata over HTTP", At("http-manager"), Block, "InsecureMetadata");
        Check("Claims without explicit identity requirement", At("claim"), Review, "NoExplicitIdentityRequirement");
        Check("Inline policy", At("inline"), Review, "UnresolvedPolicy");
        if (At("normal") is not { Verdict: Configured, Route.Schemes: [{ Name: "api" }] } ||
            At("metadata") is not { Verdict: Configured, Route.Schemes: [{ Name: "metadata", Jwt.UsesMetadata: true }] } ||
            report.Verdict != CheckFailed) throw new InvalidOperationException("Authentication scheme selection");
        tests.Add(new("Authenticate differs from challenge", Configured, "api"));
        tests.Add(new("Authority without metadata download", Configured, "metadata"));
        tests.AddRange(await Bypasses.Run(keys));
        return tests.ToArray();
    }
}

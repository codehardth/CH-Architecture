using Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Authorization.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

namespace AuthenticationBoundary.AspNetCore;

public sealed record Report(Verdict Verdict, string[] Issues, Result[] Endpoints);

public static class Inspector
{
    // Run after mapping endpoints. No requests, file lookup or metadata downloads by this reader.
    public static async Task<Report> InspectAsync(WebApplication app)
    {
        var services = app.Services;
        var schemes = services.GetService<IAuthenticationSchemeProvider>();
        var provider = services.GetService<IAuthorizationPolicyProvider>();
        var endpoints = ((IEndpointRouteBuilder)app).DataSources.SelectMany(ds => ds.Endpoints).ToArray();
        if (provider != null && provider.GetType() != typeof(DefaultAuthorizationPolicyProvider))
            return new(Verdict.Review, ["CustomPolicyProvider"], []);
        // An empty provider lets DISC02 enumerate apps without authorization services.
        var reader = provider ?? new DefaultAuthorizationPolicyProvider(Options.Create(new AuthorizationOptions()));
        var rows = await EndpointReader.Read(endpoints, reader);
        if (rows.Length == 0) return new(Verdict.Review, ["EmptyInventory"], []);
        var results = new List<Result>();
        foreach (var entry in rows)
        {
            var r = entry.Route;
            var unresolved = entry.Issues.Where(x => x is not ("Schemes" or "Roles")).ToList();
            if (provider == null && r.Rules.Length > 0) unresolved.Add("NoAuthorizationServices");
            var source = entry.Selection switch
            {
                Selection.Default => Source.Default,
                Selection.Fallback => Source.Fallback,
                Selection.Explicit => Source.Explicit,
                Selection.None => Source.None,
                _ => Source.Unresolved
            };
            // DISC02 preserves IAuthorizeData in order. Inline policies and custom requirements
            // cannot be reconstructed from that representation and must remain unresolved.
            if (r.Inline || provider == null && r.Rules.Length > 0) source = Source.Unresolved;
            AuthorizationPolicy? policy = null;
            if (source is not (Source.Unresolved or Source.None))
            {
                var declarations = r.Rules.Select(rule => new AuthorizeAttribute
                    { Policy = rule.Policy, Roles = rule.Roles, AuthenticationSchemes = rule.Schemes });
                policy = await AuthorizationPolicy.CombineAsync(reader, declarations);
            }
            var requiresIdentity = policy?.Requirements.Any(req => req is DenyAnonymousAuthorizationRequirement) == true;
            var chosen = policy?.AuthenticationSchemes.Distinct(StringComparer.Ordinal).ToArray() ?? [];
            var explicitSchemes = chosen.Length > 0;
            if (policy != null && !explicitSchemes && schemes != null)
            {
                var active = await schemes.GetDefaultAuthenticateSchemeAsync();
                if (active != null) chosen = [active.Name];
            }
            var selected = new List<Scheme>();
            foreach (var name in chosen)
                selected.Add(await Describe(services, schemes, name));
            results.Add(Boundary.Evaluate(new(r.Key, source, r.Anonymous, requiresIdentity,
                explicitSchemes, selected.ToArray(), unresolved.ToArray())));
        }
        return new(Boundary.Level(results.Select(r => r.Verdict).ToArray()), [], results.ToArray());
    }

    private static async Task<Scheme> Describe(IServiceProvider services, IAuthenticationSchemeProvider? schemes, string name)
    {
        var scheme = schemes == null ? null : await schemes.GetSchemeAsync(name);
        if (scheme == null) return new(name, Handler.Missing, false, null);
        if (scheme.HandlerType != typeof(JwtBearerHandler)) return new(name, Handler.Other, false, null);
        try
        {
            var options = services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>().Get(name);
            var forwarded = options.ForwardAuthenticate != null || options.ForwardDefault != null ||
                options.ForwardDefaultSelector != null;
            return new(name, Handler.JwtBearer, forwarded, Read(options));
        }
        catch (Exception ex) when (ex is OptionsValidationException or InvalidOperationException or ArgumentException)
        {
            return new(name, Handler.InvalidOptions, false, null);
        }
    }

    private static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);
    private static JwtChecks Read(JwtBearerOptions options)
    {
        var p = options.TokenValidationParameters;
        var config = options.Configuration;
        var remote = options.ConfigurationManager is ConfigurationManager<OpenIdConnectConfiguration>;
        var explicitConfig = options.ConfigurationManager is StaticConfigurationManager<OpenIdConnectConfiguration>
            && config != null;
        var secure = options.RequireHttpsMetadata && Uri.TryCreate(options.MetadataAddress, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps;
        var ordinary = new JwtBearerEvents();
        var events = options.Events;
        var custom = options.UseSecurityTokenValidators || options.TokenHandlers.Count != 1 ||
            options.TokenHandlers[0].GetType() != typeof(JsonWebTokenHandler) ||
            options.EventsType != null || events?.GetType() != typeof(JwtBearerEvents) ||
            events.OnTokenValidated != ordinary.OnTokenValidated || events.OnMessageReceived != ordinary.OnMessageReceived ||
            events.OnAuthenticationFailed != ordinary.OnAuthenticationFailed ||
            options.ConfigurationManager != null && !remote && !explicitConfig ||
            p.SignatureValidator != null || p.SignatureValidatorUsingConfiguration != null ||
            p.IssuerSigningKeyValidator != null || p.IssuerSigningKeyValidatorUsingConfiguration != null ||
            p.IssuerSigningKeyResolver != null || p.IssuerSigningKeyResolverUsingConfiguration != null ||
            p.IssuerValidator != null || p.IssuerValidatorUsingConfiguration != null ||
            p.AudienceValidator != null || p.LifetimeValidator != null || p.TokenReader != null ||
            p.TransformBeforeSignatureValidation != null || p.ConfigurationManager != null;
        return new(p.RequireSignedTokens, p.ValidateIssuerSigningKey,
            remote || p.IssuerSigningKey != null || p.IssuerSigningKeys?.Any() == true ||
                explicitConfig && config!.SigningKeys.Count > 0,
            p.ValidateIssuer, remote || Present(p.ValidIssuer) || p.ValidIssuers?.Any(Present) == true ||
                explicitConfig && Present(config!.Issuer),
            p.ValidateAudience, p.RequireAudience, Present(p.ValidAudience) || p.ValidAudiences?.Any(Present) == true,
            p.ValidateLifetime, p.RequireExpirationTime, p.ClockSkew.TotalSeconds, remote, secure, custom);
    }
}

namespace AuthenticationBoundary;

public enum Verdict { Configured, Review, Block, CheckFailed }
public enum Source { None, Default, Fallback, Explicit, Unresolved }
public enum Handler { JwtBearer, Other, Missing, InvalidOptions }

// No token, key, claim value, authority URL or audience string crosses this boundary.
public sealed record JwtChecks(
    bool RequireSignedTokens, bool ValidateSigningKey, bool KeySource,
    bool ValidateIssuer, bool IssuerSource, bool ValidateAudience, bool RequireAudience, bool AudienceSource,
    bool ValidateLifetime, bool RequireExpiration, double ClockSkewSeconds,
    bool UsesMetadata, bool SecureMetadata, bool CustomMetadata, bool CustomValidation);
public sealed record Scheme(string Name, Handler Handler, bool Forwarded, JwtChecks? Jwt);
public sealed record Route(string Endpoint, Source Policy, bool Anonymous, bool RequiresIdentity,
    bool PolicySchemes, Scheme[] Schemes, string[] Unresolved);
public sealed record Finding(Verdict Level, string Code, string? Scheme = null);
public sealed record Result(Route Route, Verdict Verdict, Finding[] Findings);

public static class Boundary
{
    public static Verdict Level(Verdict[] levels) =>
        levels.Any(l => l == Verdict.CheckFailed) ? Verdict.CheckFailed :
        levels.Any(l => l == Verdict.Block) ? Verdict.Block :
        levels.Any(l => l == Verdict.Review) ? Verdict.Review : Verdict.Configured;

    public static Result Evaluate(Route route)
    {
        var unresolved = route.Unresolved.Select(code =>
            new Finding(code == "MissingPolicy" ? Verdict.CheckFailed : Verdict.Review, code));
        var issues = unresolved.Concat(Protection(route)).Distinct().ToArray();
        return new(route, Level(issues.Select(f => f.Level).ToArray()), issues);
    }

    private static Finding[] Protection(Route route)
    {
        if (route.Policy == Source.Unresolved) return [new(Verdict.Review, "UnresolvedPolicy")];
        if (route.Anonymous) return [new(Verdict.Review, "AllowAnonymous")];
        if (route.Policy == Source.None) return [new(Verdict.Review, "NoPolicy")];
        Finding?[] risks = [
            !route.RequiresIdentity ? new(Verdict.Review, "NoExplicitIdentityRequirement") : null,
            route.Schemes.Length == 0 ? new(Verdict.Review, "NoAuthenticateScheme") : null,
            route.Schemes.Length > 1 ? new(Verdict.Review, "MultipleSchemes") : null
        ];
        return risks.OfType<Finding>().Concat(route.Schemes.SelectMany(s => Check(s))).ToArray();
    }

    // The framework allows five minutes. A longer allowance keeps expired tokens usable.
    private const double DefaultClockSkewSeconds = 300;

    private static Finding[] Check(Scheme scheme)
    {
        var name = scheme.Name;
        if (scheme.Handler == Handler.Missing) return [new(Verdict.CheckFailed, "MissingScheme", name)];
        if (scheme.Handler == Handler.InvalidOptions) return [new(Verdict.CheckFailed, "InvalidOptions", name)];
        if (scheme.Forwarded) return [new(Verdict.Review, "ForwardedScheme", name)];
        if (scheme.Handler != Handler.JwtBearer || scheme.Jwt is not { } jwt)
            return [new(Verdict.Review, "UnverifiedHandler", name)];
        if (jwt.CustomValidation) return [new(Verdict.Review, "CustomValidation", name)];

        Finding?[] findings = [
            !jwt.RequireSignedTokens ? new(Verdict.Block, "SignedTokenNotRequired", name) : null,
            !jwt.ValidateSigningKey ? new(Verdict.Review, "SigningKeyValidationOff", name) : null,
            !jwt.KeySource ? new(Verdict.Review, "KeySourceUnknown", name) : null,
            !jwt.ValidateIssuer ? new(Verdict.Block, "IssuerValidationOff", name) :
                !jwt.IssuerSource ? new(Verdict.Review, "IssuerUnknown", name) : null,
            !jwt.ValidateAudience ? new(Verdict.Block, "AudienceValidationOff", name) :
                !jwt.AudienceSource ? new(Verdict.Review, "AudienceUnknown", name) : null,
            !jwt.RequireAudience ? new(Verdict.Block, "AudienceNotRequired", name) : null,
            !jwt.ValidateLifetime ? new(Verdict.Block, "LifetimeValidationOff", name) : null,
            !jwt.RequireExpiration ? new(Verdict.Block, "ExpirationNotRequired", name) : null,
            jwt.ClockSkewSeconds > DefaultClockSkewSeconds ? new(Verdict.Review, "LongClockSkew", name) : null,
            jwt.UsesMetadata && !jwt.SecureMetadata ? new(Verdict.Block, "InsecureMetadata", name) : null,
            jwt.UsesMetadata && jwt.CustomMetadata ? new(Verdict.Review, "CustomMetadataClient", name) : null
        ];
        return findings.OfType<Finding>().ToArray();
    }
}

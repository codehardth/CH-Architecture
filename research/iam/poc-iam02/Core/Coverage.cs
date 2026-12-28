using AuthenticationBoundary;

namespace AuthorizationCoverage;

public enum Check { Identity, Permission, Role, OtherClaim, Unknown }
public sealed record Requirement(Check Kind, string[] AnyOf);
public sealed record Evidence(string Method, string Path, Source Source, bool Anonymous, string[] Policies,
    Requirement[] AllOf, Verdict Authentication, string[] Issues)
{
    public string Endpoint => $"{Method} {Path}";
}

public sealed record Snapshot(Evidence[] Endpoints, string[] Issues);
public sealed record Convention(string Method, string Template);
public sealed record Resource(string Segment, string Name);
public sealed record Approval(string Method, string Path, string Owner, string Reason, DateOnly Expires);
public sealed record Expectations(string BasePath, Convention[] Conventions, Resource[] Resources, Approval[] Exceptions,
    DateOnly AsOf);
public sealed record Decision(string Endpoint, string? Expected, Verdict Verdict, string Code, Approval? Exception = null);
public sealed record Report(Verdict Verdict, Decision[] Endpoints, string[] Issues);

public static class Coverage
{
    public static Report Evaluate(Snapshot snapshot, Expectations? rules = null)
    {
        var rows = snapshot.Endpoints.Select(e => EvaluateRoute(e, rules)).ToArray();
        var orphan = rules != null && rules.Exceptions.Any(a => !snapshot.Endpoints.Any(e =>
            e.Method == a.Method && e.Path == a.Path));
        var issues = orphan ? snapshot.Issues.Append("UnusedException").ToArray() : snapshot.Issues;
        var level = rows.Any(r => r.Verdict == Verdict.CheckFailed) ? Verdict.CheckFailed :
            rows.Any(r => r.Verdict == Verdict.Block) ? Verdict.Block :
            rows.Length == 0 || issues.Length > 0 || rows.Any(r => r.Verdict == Verdict.Review)
                ? Verdict.Review : Verdict.Configured;
        return new(level, rows, issues);
    }

    private static Decision EvaluateRoute(Evidence route, Expectations? rules)
    {
        var expected = rules == null ? null : Resolve(route, rules);
        var approval = rules?.Exceptions.FirstOrDefault(x => x.Method == route.Method && x.Path == route.Path);
        var key = route.Endpoint;
        if (route.Authentication is Verdict.CheckFailed or Verdict.Block)
            return new(key, expected, route.Authentication, "AuthenticationFinding");
        if (route.Issues.Any(x => x is not ("AllowAnonymous" or "NoPolicy" or "NoExplicitIdentityRequirement") &&
            !ConcernsIdentity(x)) || route.Source == Source.Unresolved)
            return new(key, expected, Verdict.Review, "UnresolvedEvidence");
        if (approval != null)
        {
            if (approval.Expires < rules!.AsOf)
                return new(key, expected, Verdict.Block, "ExpiredException", approval);
            if (route.Anonymous)
                return new(key, expected, Verdict.Configured, "ReviewedAnonymous", approval);
            // A stale exception cannot cancel a missing permission on a protected route.
            var mismatch = CheckRequirements(route, expected, rules != null);
            return mismatch.Verdict == Verdict.Block ? mismatch :
                new(key, expected, Verdict.Review, "ExceptionMismatch", approval);
        }
        return CheckRequirements(route, expected, rules != null);
    }

    // These findings question who the caller is, not which requirements the route declares.
    // Any other code, including one added to IAM01 later, leaves the requirements unresolved.
    private static bool ConcernsIdentity(string code) => code is "SigningKeyValidationOff" or "KeySourceUnknown"
        or "IssuerUnknown" or "AudienceUnknown" or "LongClockSkew" or "CustomMetadataClient" or "CustomValidation"
        or "UnverifiedHandler" or "ForwardedScheme" or "MultipleSchemes" or "NoAuthenticateScheme" or "ClaimsTransformation";

    // An open question about identity cannot excuse a wrong permission. It only prevents a clean result.
    private static Decision CheckRequirements(Evidence route, string? expected, bool conventionMode)
    {
        var result = CompareRequirements(route, expected, conventionMode);
        if (result.Verdict != Verdict.Configured) return result;
        if (!route.AllOf.Any(r => r.Kind == Check.Identity))
            return result with { Verdict = Verdict.Review, Code = "IdentityUnconfirmed" };
        return route.Authentication != Verdict.Configured || route.Issues.Any(ConcernsIdentity)
            ? result with { Verdict = Verdict.Review, Code = "AuthenticationReview" } : result;
    }

    private static Decision CompareRequirements(Evidence route, string? expected, bool conventionMode)
    {
        var key = route.Endpoint;
        if (route.Anonymous || route.Source == Source.None)
            return new(key, expected, expected == null ? Verdict.Review : Verdict.Block,
                route.Anonymous ? "AllowAnonymous" : "NoPolicy");
        if (route.AllOf.Any(r => r.Kind is Check.OtherClaim or Check.Unknown))
            return new(key, expected, Verdict.Review, "UnmodelledRequirement");
        if (expected != null)
        {
            // Requirements are ANDed. A permission with multiple alternatives can be
            // satisfied by another value. Only a singleton clause demands this permission.
            var required = route.AllOf.Any(r => r.Kind == Check.Permission &&
                r.AnyOf.Length == 1 && r.AnyOf[0] == expected);
            if (required) return new(key, expected, Verdict.Configured, "PermissionRequired");
            var alternative = route.AllOf.Any(r => r.Kind == Check.Permission && r.AnyOf.Any(v => v == expected));
            return new(key, expected, Verdict.Block, alternative ? "PermissionIsOptional" : "PermissionNotRequired");
        }
        if (conventionMode) return new(key, null, Verdict.Review, "NoConventionMatch");
        if (route.AllOf.Any(r => r.Kind is Check.Role or Check.Permission && r.AnyOf.Length > 0))
            return new(key, null, Verdict.Configured, "RestrictionObserved");
        return new(key, null, Verdict.Review, route.AllOf.Any(r => r.Kind == Check.Permission)
            ? "PermissionPresenceOnly" : "AuthenticatedOnly");
    }

    private static string? Resolve(Evidence route, Expectations rules)
    {
        var pattern = rules.Conventions.FirstOrDefault(c => c.Method == route.Method);
        var prefix = rules.BasePath == "/" ? "/" : rules.BasePath + "/";
        if (pattern == null || !route.Path.StartsWith(prefix, StringComparison.Ordinal)) return null;
        var segment = route.Path.Substring(prefix.Length).Split('/')[0];
        if (segment.Length == 0 || !segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        var resource = rules.Resources.FirstOrDefault(r => r.Segment == segment)?.Name ?? segment;
        return pattern.Template.Replace("{resource}", resource, StringComparison.Ordinal);
    }
}

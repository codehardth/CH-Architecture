namespace Resolution;

public static class Resolver
{
    public const string DefaultHttp = "default-http";
    public const string DefaultMessaging = "default-messaging";
    // IAM02 reports * for an endpoint that declares no HTTP method and therefore accepts all of them.
    public const string AnyMethod = "*";

    private static bool Covers(string? broad, string? narrow) => broad == null || broad == narrow;

    private static bool Includes(Scope broad, Scope narrow) =>
        broad.Domain == narrow.Domain && Covers(broad.Service, narrow.Service) &&
        Covers(broad.Method, narrow.Method) && Covers(broad.Engine, narrow.Engine) &&
        Covers(broad.Contract, narrow.Contract) && Covers(broad.Queue, narrow.Queue) &&
        Covers(broad.Handler, narrow.Handler) &&
        (Covers(broad.Path, narrow.Path) || narrow.Path != null &&
            narrow.Path.StartsWith(broad.Path + "/", StringComparison.Ordinal));

    // A rule can concern a target without matching it. An endpoint that accepts every method also answers
    // the rule's method, and ASP.NET Core routes /api/Orders and /api/orders to the same endpoint.
    private static bool Concerns(Scope rule, Scope target) => !Includes(rule, target) && Includes(
        rule with { Method = target.Method == AnyMethod ? null : rule.Method, Path = rule.Path?.ToLowerInvariant() },
        target with { Path = target.Path?.ToLowerInvariant() });

    // Specificity is set inclusion. A service-only rule and a contract-only
    // rule overlap but neither contains the other. File order never breaks ties.
    private static string? Expand(string pattern, Scope target)
    {
        if (!pattern.StartsWith("{resource}.", StringComparison.Ordinal)) return pattern;
        if (target.Path == null || !target.Path.StartsWith("/api/", StringComparison.Ordinal)) return null;
        var segment = target.Path.Substring(5).Split('/')[0];
        if (segment.Length == 0 || !segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_')) return null;
        return segment + pattern.Substring("{resource}".Length);
    }

    private static Finding Evaluate(Fact fact, string expected)
    {
        var prior = fact.Default;
        if (fact.Target.Domain == Domain.Messaging)
        {
            if (fact.Mode == null) return new(Level.Review, "UnknownProcessing");
            if (fact.Mode != expected) return new(Level.Block, "ProcessingMismatch");
            if (expected == "durable-inbox" && fact.InboxRow != true)
                return fact.InboxRow == false ? new(Level.Block, "MissingInboxRow") : new(Level.Review, "UnverifiedInbox");
            return prior.Level == Level.Review ? prior : new(Level.Pass, "ProcessingConfirmed");
        }
        if (prior.Code == "AllowAnonymous") return new(Level.Block, "AllowAnonymous");
        if (prior.Code == "NoPolicy") return new(Level.Block, "NoPolicy");
        if (prior.Code is "UnresolvedEvidence" or "UnmodelledRequirement" or "AuthenticationFinding") return prior;
        if (!fact.Required.Any(x => x == expected))
            return new(Level.Block, fact.Alternatives.Any(x => x == expected)
                ? "PermissionIsOptional" : "PermissionNotRequired");
        return prior.Level == Level.Review ? prior : new(Level.Pass, "PermissionRequired");
    }

    private static Decision Resolve(Fact fact, Policy policy, DateOnly today)
    {
        var target = fact.Target;
        var matches = policy.Conventions.Where(r => Includes(r.Scope, target))
            .OrderBy(r => r.Id, StringComparer.Ordinal).ToArray();
        var best = matches.Where(r => !matches.Any(other =>
            other.Scope != r.Scope && Includes(r.Scope, other.Scope))).ToArray();
        var ids = best.Length == 0
            ? new[] { target.Domain == Domain.Http ? DefaultHttp : DefaultMessaging }
            : best.Select(r => r.Id).ToArray();
        var values = best.Select(r => Expand(r.Require, target)).Distinct().ToArray();
        var expected = values.Length == 1 ? values[0] : null;
        // Such a rule can neither confirm the target nor leave it to a clean default.
        var uncertain = policy.Conventions.Any(r => Concerns(r.Scope, target));
        var before = uncertain && fact.Default.Level == Level.Pass
                ? new(Level.Review, target.Method == AnyMethod ? "UnboundedMethod" : "PathCaseDiffers") :
            best.Length == 0 || fact.Default.Level is Level.Block or Level.CheckFailed ? fact.Default :
            values.Any(v => v == null) ? new(Level.Review, "UnresolvedResource") :
            expected == null ? new(Level.Review, "AmbiguousConvention") : Evaluate(fact, expected);

        // A waiver never clears an unrelated finding or picks a winner.
        var approval = policy.Exceptions.SingleOrDefault(a => a.Target == target);
        var applied = approval != null && today <= approval.Expires && !uncertain && ids.Length == 1 && ids[0] == approval.Rule &&
            (approval.Allow == "anonymous" && before.Code == "AllowAnonymous" && fact.Default.Code == "AllowAnonymous" ||
             approval.Allow == fact.Mode && expected == "durable-inbox" && before.Code == "ProcessingMismatch" &&
             fact.Default.Level == Level.Pass);
        return new(fact.Pointer, matches.Select(r => r.Id).ToArray(), ids, expected, before,
            applied ? new(Level.Pass, "ApprovedException") : before, applied ? approval!.Id : null);
    }

    private static Audit Inspect(Approval approval, Fact[] facts, Decision[] rows, DateOnly today)
    {
        if (today > approval.Expires) return new(approval.Id, "Expired", Level.Block);
        if (!facts.Any(f => f.Target == approval.Target)) return new(approval.Id, "Unused", Level.Review);
        return rows.Any(d => d.Applied == approval.Id) ? new(approval.Id, "Applied", Level.Pass)
            : new(approval.Id, "Mismatch", Level.Review);
    }

    public static ResolutionReport Run(Input input, Policy policy, DateOnly today)
    {
        if (input.Facts.Select(f => f.Target).Distinct().Count() != input.Facts.Length ||
            policy.Exceptions.Select(a => a.Target).Distinct().Count() != policy.Exceptions.Length)
            return new(Level.CheckFailed, [], [], [new(Level.CheckFailed, "DuplicateIdentity")]);
        var rows = input.Facts.Select(f => Resolve(f, policy, today)).ToArray();
        var audit = policy.Exceptions.OrderBy(e => e.Id, StringComparer.Ordinal)
            .Select(a => Inspect(a, input.Facts, rows, today)).ToArray();
        Finding[] issues = [
            .. input.Issues,
            .. (rows.Length == 0 ? new[] { new Finding(Level.Review, "EmptySource") } : new Finding[0]),
            .. policy.Conventions.Where(r => !rows.Any(d => d.Matching.Any(id => id == r.Id)))
                .OrderBy(r => r.Id, StringComparer.Ordinal).Select(r => new Finding(Level.Review, "Unused:" + r.Id))
        ];
        var levels = rows.Select(r => r.Result.Level).Concat(audit.Select(a => a.Level))
            .Concat(issues.Select(i => i.Level)).ToArray();
        var level = levels.Any(x => x == Level.CheckFailed) ? Level.CheckFailed :
            levels.Any(x => x == Level.Block) ? Level.Block : levels.Any(x => x == Level.Review) ? Level.Review : Level.Pass;
        return new(level, rows, audit, issues);
    }
}

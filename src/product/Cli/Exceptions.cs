using System.Globalization;
using Architecture.Policy;
using Architecture.Reader;
using YamlDotNet.Core;

namespace ChArch;

// The source and destination of a reference, or the physical identity used by baseline create.
internal sealed record ExceptionKey(string Rule, string Project, string? Target = null,
    string? File = null, string? Subject = null, string? Detail = null);
internal sealed record Permission(ExceptionKey Key, string Reason, DateOnly Expires, Mark At);
internal sealed record ExceptionEvidence(ExceptionKey Key, string Reason, DateOnly Expires, string Status,
    Diagnostic? Finding = null)
{
    public override string ToString() =>
        $"{Status} {Key.Rule} · {Key.Project} · {Key.Target ?? $"{Key.File} {Key.Subject}"} · " +
        $"expires {Expires.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} UTC · {Reason}" +
        (Finding is { Line: > 0 } d ? $" · {d.File}({d.Line},{d.Column})" : "");
}

internal sealed class ExpiredPermissions(Diagnostic[] issues) : Exception
{
    public Diagnostic[] Issues => issues;
}

internal static class Exceptions
{
    public static Permission[] Read(Node root, string? core, string[]? allowed, ProjectRule[]? members = null)
    {
        if (!root.Has("exceptions")) return [];
        var permissions = new List<Permission>();
        var seen = new HashSet<ExceptionKey>();
        foreach (var item in root["exceptions"].Sequence())
        {
            item.Map("rule project reason expires", "target", "file", "subject", "detail");
            var rule = item["rule"].Text();
            var project = item["project"].Text();
            var member = members?.FirstOrDefault(p => p.Project == project);
            if (core != project && member == null)
                throw item["project"].Error("SPEC004", "Expected a checked project in this policy");
            var reason = item["reason"].Text().Trim();
            if (!DateOnly.TryParseExact(item["expires"].Literal(), "yyyy-MM-dd",
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var expires))
                throw item["expires"].Error("SPEC004", "Expected a calendar date in YYYY-MM-DD form");
            ExceptionKey key;
            if (rule == "AR004")
            {
                item.Map("rule project target reason expires");
                if (member == null && allowed == null)
                    throw item["rule"].Error("SPEC004", "AR004 requires dependencies.allowProjects");
                var target = item["target"].Text();
                try { Configuration.Project(target); }
                catch (Exception ex) when (ex is Problem or IOException or UnauthorizedAccessException)
                {
                    throw item["target"].Error("SPEC004", "Expected an existing repository-relative .csproj without symlinks");
                }
                if (target == project || members != null && !members.Any(p => p.Project == target))
                    throw item["target"].Error("SPEC004", "Expected a different project within scope");
                if (member?.Allowed.Contains(target) == true || allowed?.Contains(target) == true)
                    throw item["target"].Error("SPEC004", "Target already permitted by allowProjects");
                key = new(rule, project, target);
            }
            else
            {
                if (core == null || !Engine.CanExcept(rule, "warning"))
                    throw item["rule"].Error("SPEC004", "This rule cannot be excepted in this profile");
                item.Map("rule project file subject detail reason expires");
                var file = item["file"].Text();
                if (file.Contains('\\') || file.Contains(':') || file.Contains('*') || file.Contains('?') ||
                    file.Split('/').Any(p => p is "" or "." or ".."))
                    throw item["file"].Error("SPEC004", "Expected an exact repository path or generator name");
                var subject = item["subject"].Text();
                // A pointer parameter has an asterisk of its own, as in M:Quote.Read(System.Int32*).
                if (subject.Split('(')[0].Contains('*') || subject.Contains('?'))
                    throw item["subject"].Error("SPEC004", "Expected an exact baseline subject");
                var detail = item["detail"].Literal();
                if (detail.Length != 64 || !detail.All(char.IsAsciiHexDigitLower))
                    throw item["detail"].Error("SPEC004", "Expected the 64 lowercase hex digits of a baseline detail");
                if (rule == "FC012M" && (!root.Has("purity") || !root["purity"].Has("entities")))
                    throw item["rule"].Error("SPEC004", "FC012M requires a pragmatic entity policy");
                if (rule == "FC012G" && (file != subject || root.Has("acceptedGenerators") &&
                        root["acceptedGenerators"].Sequence().Any(g => g.Text() == subject)))
                    throw item["subject"].Error("SPEC004", "Use the same unaccepted generator name for file and subject");
                key = new(rule, project, File: file, Subject: subject, Detail: detail);
            }
            if (!seen.Add(key)) throw item.Error("SPEC006", "Duplicate exception for this finding");
            permissions.Add(new(key, reason, expires, item["expires"].At));
        }
        return [.. permissions];
    }

    // A stale policy cannot pass via a baseline or an unchanged PR. A PR may still repair a stale base.
    public static void RequireCurrent(Permission[] permissions, DateOnly today, string policy)
    {
        var expired = new List<Diagnostic>();
        for (var i = 0; i < permissions.Length; i++)
        {
            var p = permissions[i];
            if (Engine.Expired(p.Expires, today))
                expired.Add(new("SPEC008", "error",
                    $"exceptions[{i}].expires · Expired {p.Key.Rule} exception for {p.Key.Project} " +
                    $"({p.Expires.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)} UTC). Remove it or review a new expiry.",
                    policy, (int)p.At.Line, (int)p.At.Column));
        }
        if (expired.Count != 0) throw new ExpiredPermissions([.. expired]);
    }

    public static Report Apply(Report report, Permission[] permissions, Unresolved mode, bool validating = false)
    {
        if (permissions.Length == 0 || report.Exit == 2) return report;
        var evidence = permissions.Select(p => new ExceptionEvidence(p.Key, p.Reason, p.Expires,
            validating ? "configured" : "unused")).ToArray();
        if (validating) return report with { Exceptions = evidence };
        if (report.Summary != null && permissions.Any(p => p.Key.Rule != "AR004"))
            throw new Problem("AR006", "Individual findings are required to match purity exceptions.");
        var remaining = permissions.Select((p, index) => (p.Key, index)).ToDictionary(p => p.Key, p => p.index);
        var retained = new List<Diagnostic>();
        foreach (var d in report.Diagnostics)
        {
            if (d is { Anchor: { } anchor, File: { } file, Count: null } && Engine.CanExcept(d.Id, d.Severity))
            {
                var key = d.Id == "AR004" ? new ExceptionKey(d.Id, file, anchor.Subject)
                    : new ExceptionKey(d.Id, report.Project!, File: anchor.File ?? file,
                        Subject: anchor.Subject, Detail: anchor.Detail);
                // A second occurrence of the same operation still needs its own decision.
                if (remaining.Remove(key, out var index))
                {
                    evidence[index] = evidence[index] with { Status = "applied", Finding = d with { Anchor = null } };
                    continue;
                }
            }
            retained.Add(d);
        }
        var (status, exit) = Adapter.Decide(mode, [.. retained]);
        return report with { Status = status, Exit = exit, Diagnostics = [.. retained], Exceptions = evidence };
    }
}

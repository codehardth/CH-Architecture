using Verdict = AuthenticationBoundary.Verdict;
using AuthorizationCoverage;
using Resolution;
using System.Text.RegularExpressions;
using Mq = Adapters;

namespace Study;

public static class Capture
{
    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid evidence");
    }

    private static bool Valid(string? s) =>
        !string.IsNullOrWhiteSpace(s) && s.Trim() == s && !s.Any(char.IsControl);

    public static Input Http(string service, Snapshot snapshot)
    {
        Require(Regex.IsMatch(service, @"\A[A-Za-z0-9_][A-Za-z0-9_.+-]*\z", RegexOptions.NonBacktracking));
        Require(snapshot.Issues.All(Valid));
        foreach (var e in snapshot.Endpoints)
        {
            if (e == null) throw new InvalidDataException("Null endpoint");
            Require(Valid(e.Method) && Valid(e.Path) && e.Path.StartsWith('/') &&
                (e.Method == Resolver.AnyMethod || e.Method.All(char.IsAsciiLetterUpper)) &&
                e.Policies.All(Valid) && e.Issues.All(Valid) &&
                e.AllOf.All(c => c != null && c.AnyOf.All(Valid)));
        }
        var baseline = Coverage.Evaluate(snapshot);
        var facts = snapshot.Endpoints.Select((e, i) =>
        {
            var check = baseline.Endpoints[i];
            var observed = new Finding(check.Verdict switch
            {
                Verdict.Configured => Level.Pass, Verdict.Review => Level.Review,
                Verdict.Block => Level.Block, _ => Level.CheckFailed
            }, check.Code);
            // An approval addresses only an explicit anonymous marker. IAM02 already separates issues that
            // leave the route unresolved from application-wide ones, such as a claims transformation.
            if (check.Code == "AllowAnonymous" && !(e.Anonymous && e.Issues.Contains("AllowAnonymous")))
                observed = new(Level.Review, "UnresolvedEvidence");
            var permissions = e.AllOf.Where(x => x.Kind == Check.Permission).ToArray();
            return new Fact(new(Domain.Http, service, e.Method, e.Path), $"/endpoints/{i}", observed,
                permissions.Where(p => p.AnyOf.Length == 1).Select(p => p.AnyOf[0]).ToArray(),
                permissions.SelectMany(p => p.AnyOf).ToArray());
        }).ToArray();
        return new(facts, snapshot.Issues.Length == 0 ? [] : [new(Level.Review, "SnapshotIssues")]);
    }

    public static Input Messaging(Mq.Observation sample)
    {
        var check = Mq.Analysis.Inspect(sample);
        Require(check.Verdict != Mq.Verdict.CheckFailed);
        Finding[] issues = [
            .. check.Changes.Select(c => new Finding(Level.Block, c)),
            .. check.Gaps.Select(c => new Finding(Level.Review, c))
        ];
        var facts = sample.Listeners.Select((l, i) =>
        {
            var observed = check.Changes.Length > 0 ? new Finding(Level.Block, "DeliveryFinding") :
                l.Contract != sample.Published.Contract ? new(Level.Review, "UnexercisedListener") :
                l.Mode == Mq.Processing.Unknown ? new(Level.Review, "UnknownProcessing") :
                check.Gaps.Length != 0 ? new(Level.Review, "IncompleteEvidence") :
                new(Level.Pass, "DeliveryObserved");
            var mode = l.Mode switch
            {
                Mq.Processing.Inline => "inline", Mq.Processing.BufferedInMemory => "buffered",
                Mq.Processing.Durable => "durable-inbox", _ => null
            };
            var target = new Scope(Domain.Messaging, l.Service, Engine: sample.Engine.ToString(),
                Contract: l.Contract, Queue: l.Queue, Handler: l.Handler);
            // The source has one inbox probe per publication. Never attribute
            // a single row to multiple consumers, or to a contract that was not published.
            return new Fact(target, $"/listeners/{i}", observed, [], [], mode,
                sample.Listeners.Length == 1 && l.Contract == sample.Published.Contract ? sample.InboxRow : null);
        }).ToArray();
        return new(facts, issues);
    }
}

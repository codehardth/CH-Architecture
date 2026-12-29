using Adapters;
using AuthorizationCoverage;
using Resolution;
using Study;
using System.Text.Json;

public sealed record Case(string Name, Input Input, Policy Policy, DateOnly Today);
// Same content as the C# arguments, with facts and issues at the top level of the OPA input document.
public sealed record Request(Fact[] Facts, Finding[] Issues, Policy Policy, DateOnly Today);

public static class Corpus
{
    private static readonly DateOnly LastDay = new(2027, 3, 31);

    // The observations and policies that DISC06 already recorded and checked.
    public static IEnumerable<Case> Recorded()
    {
        using var web = JsonDocument.Parse(File.ReadAllText("../../iam/poc-iam02/results/evidence.json"));
        var http = web.RootElement.GetProperty("runs").EnumerateArray().Select((run, i) => ($"IAM02 run {i + 1}",
            Study.Capture.Http("shop", new(run.GetProperty("rows").EnumerateArray()
                .Select(r => Wire.Read<Evidence>(r.GetProperty("route").GetRawText())).ToArray(), []))));
        var mq = Wire.Read<Observation[]>(File.ReadAllText("../poc-disc05/results/evidence.json"))
            .Select(o => ($"{o.Engine} / {o.Scenario}", Study.Capture.Messaging(o)));
        return Variants(http.ToArray(), Parse("http", Domain.Http)).Concat(Variants(mq.ToArray(), Parse("messaging", Domain.Messaging)));
    }

    private static Policy Parse(string name, Domain domain) =>
        PolicyFile.Parse(File.ReadAllText($"../poc-disc06/{name}.yaml"), domain);

    private static IEnumerable<Case> Variants((string Name, Input Input)[] inputs, Policy policy) => inputs.SelectMany(x => new[]
    {
        new Case(x.Name + ", defaults", x.Input, new([], []), LastDay),
        new Case(x.Name + ", conventions", x.Input, policy with { Exceptions = [] }, LastDay),
        new Case(x.Name + ", last day", x.Input, policy, LastDay),
        new Case(x.Name + ", day after", x.Input, policy, LastDay.AddDays(1))
    });

    // Small vocabularies make overlaps, ties, duplicates and near misses common. The seed is fixed.
    public static IEnumerable<Case> Generated(int count)
    {
        var random = new Random(20261229);
        T Pick<T>(params T[] values) => values[random.Next(values.Length)];
        string? Maybe(params string[] values) => random.Next(2) == 0 ? null : Pick(values);
        for (var n = 0; n < count; n++)
        {
            var http = random.Next(2) == 0;
            Scope Target() => http
                ? new(Domain.Http, Pick("shop", "admin"), Pick("GET", "POST", "*"),
                    Pick("/api/orders", "/api/Orders", "/api/orders/{id}", "/api/ordersx", "/api/", "/api", "/", "/api/{id}", "/API/orders"))
                : new(Domain.Messaging, Pick("inventory", "billing"), Engine: Pick("Wolverine", "MassTransit"),
                    Contract: Pick("A", "B"), Queue: Pick("stock", "audit"), Handler: Pick("H1", "H2"));
            Scope Narrow() => http
                ? new(Domain.Http, Maybe("shop", "admin"), Pick("GET", "POST"), Pick("/api", "/api/orders", "/api/Orders"))
                : new(Domain.Messaging, Maybe("inventory", "billing"), Engine: Maybe("Wolverine", "MassTransit"),
                    Contract: Maybe("A", "B"), Queue: Maybe("stock", "audit"));
            Finding Observed() => http
                ? Pick(new(Level.Pass, "Configured"), new(Level.Pass, "Configured"), new Finding(Level.Review, "AllowAnonymous"),
                    new(Level.Review, "NoPolicy"), new(Level.Review, "UnresolvedEvidence"), new(Level.Review, "UnmodelledRequirement"),
                    new(Level.Review, "AuthenticationOnly"), new(Level.Block, "AuthenticationFinding"), new(Level.CheckFailed, "InvalidRoute"))
                : Pick(new(Level.Pass, "DeliveryObserved"), new(Level.Pass, "DeliveryObserved"),
                    new Finding(Level.Review, "IncompleteEvidence"), new(Level.Block, "DeliveryFinding"));
            string[] Permissions() => Enumerable.Range(0, random.Next(3))
                .Select(_ => Pick("orders.read", "order.read", "orders.write")).Distinct().ToArray();
            var facts = Enumerable.Range(0, random.Next(6)).Select(i => new Fact(Target(), $"/f/{i}", Observed(),
                http ? Permissions() : [], http ? Permissions() : [],
                http ? null : Maybe("inline", "buffered", "durable-inbox"),
                http ? null : Pick<bool?>(null, true, false))).ToArray();
            // Real captures never repeat a target. Keep some repeats to exercise the refusal.
            if (random.Next(8) != 0) facts = facts.DistinctBy(f => f.Target).ToArray();
            var rules = Enumerable.Range(0, random.Next(5)).Select(i => new Rule($"rule-{random.Next(10)}{i}", Narrow(),
                http ? Pick("{resource}.read", "order.read", "{resource}.write", "orders.read") : Pick("inline", "buffered", "durable-inbox", "durable-inbox"))).ToArray();
            var approvals = Enumerable.Range(0, random.Next(4)).Select(i => new Resolution.Approval($"waiver-{i}",
                rules.Length == 0 || random.Next(4) == 0 ? http ? Resolver.DefaultHttp : Resolver.DefaultMessaging : Pick(rules).Id,
                facts.Length == 0 || random.Next(4) == 0 ? Target() : Pick(facts).Target,
                http ? "anonymous" : Pick("inline", "buffered"), "team", "reason", LastDay.AddDays(random.Next(-1, 2)))).ToArray();
            if (random.Next(8) != 0) approvals = approvals.DistinctBy(a => a.Target).ToArray();
            Finding[] issues = random.Next(5) == 0 ? [new(Pick(Level.Review, Level.Block), "SnapshotIssues")] : [];
            yield return new($"generated {n}", new(facts, issues), new(rules, approvals), LastDay);
        }
    }

    // One snapshot of distinct routes for the timing runs.
    public static Case Large(int size) => new($"{size} routes", new(Enumerable.Range(0, size).Select(i => new Fact(
        new(Domain.Http, "shop", i % 2 == 0 ? "GET" : "POST", $"/api/r{i}/x"), $"/f/{i}", new(Level.Pass, "Configured"),
        [$"r{i}.read"], [$"r{i}.read"])).ToArray(), []), Parse("http", Domain.Http), LastDay);

    public static Request ToRequest(Case c) => new(c.Input.Facts, c.Input.Issues, c.Policy, c.Today);
}

using Discovery;
using System.Text.Json;
using static Experiment;

public static class Probes
{
    public static Probe[] Run(Graph baseline, Fact[] unnamed, string realm, Example example, Action<Fact[]> verifyLocations)
    {
        var contracts = example.Contracts;
        var results = new List<Probe>();
        var facts = baseline.Facts;
        var declarations = facts.Where(f => f.Relation == Relation.Exists).Select(f => f.Subject).Distinct().ToArray();
        Entity Find(Kind kind, string name) => declarations.Single(x => x.Kind == kind && x.Name == name);
        var get = Find(Kind.Endpoint, "GET /api/orders");
        var post = Find(Kind.Endpoint, "POST /api/orders");
        var health = Find(Kind.Endpoint, "GET /api/orders/status");
        var binding = facts.Single(x => x.Subject == get && x.Relation == Relation.HandledBy);
        var assignment = facts.Single(f => f.Relation == Relation.Assigned);
        var service = Find(Kind.Service, "orders");
        var recipient = facts.Single(f => f.Relation == Relation.ConsumedBy);
        var role = assignment.Target!;
        var api = Provider.AspNetCore;
        var kc = Provider.Keycloak;

        void Assert(string name, bool ok, string outcome)
        {
            Require(ok, name);
            results.Add(new(name, Quality.Complete, outcome));
        }

        void Evaluate(string name, Graph graph, Quality quality, params string[] codes)
        {
            var before = Wire.Write(graph);
            var first = Wire.Inspect(graph);
            var again = Wire.Inspect(graph with { Facts = graph.Facts.Reverse().ToArray() });
            var found = first.Issues.Select(x => x.Code).Order(StringComparer.Ordinal).ToArray();
            Require(first.Quality == quality && found.SequenceEqual(codes.Order(StringComparer.Ordinal)),
                $"{name} got {first.Quality} {string.Join(", ", found)}");
            Require(Wire.Write(again) == Wire.Write(first) && before == Wire.Write(graph), $"stable assessment for {name}");
            results.Add(new(name, quality, found.Length > 0 ? string.Join(", ", found) : "No issues"));
        }

        void Reject(string name, Action action)
        {
            try { action(); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException)
            {
                results.Add(new(name, Quality.CheckFailed, "Rejected input"));
                return;
            }
            throw new InvalidOperationException($"Accepted {name}");
        }

        Graph Add(params Fact[] extra) => baseline with { Facts = [.. facts, .. extra] };
        Graph Drop(Func<Fact, bool> remove) => baseline with { Facts = facts.Where(f => !remove(f)).ToArray() };
        Graph ChangeSource(Provider p, Coverage coverage) => baseline with
        {
            Sources = baseline.Sources.Select(s => s.Provider == p ? new Source(p, coverage) : s).ToArray()
        };

        Assert("HTTP method in identity", get != post && declarations.Count(n => n.Kind == Kind.Endpoint) == 3 &&
            facts.Single(f => f.Subject == post && f.Relation == Relation.HandledBy).Target != binding.Target,
            "GET and POST retain distinct handlers");
        Assert("Group and endpoint metadata",
            facts.Where(f => f.Subject == get && f.Relation == Relation.UsesPolicy)
                .Select(f => f.Target!.Name).Order(StringComparer.Ordinal).SequenceEqual(["order.read", "signed-in"]) &&
            facts.Count(f => f.Relation == Relation.Targets && f.Target!.Name == "orders") == 3,
            "Both named policies and shared resource preserved");
        Assert("Anonymous override", facts.Any(f => f.Subject == health && f.Relation == Relation.Anonymous) &&
            facts.Any(f => f.Subject == health && f.Relation == Relation.UsesPolicy && f.Target!.Name == "signed-in"),
            "Both observations retained");
        verifyLocations(unnamed);
        Relation[] Stated(string name) => unnamed.Where(f => f.Subject.Name == name && Model.Authorization(f.Relation))
            .Select(f => f.Relation).ToArray();
        Assert("Default policy and missing metadata", Stated("GET /api/jobs") is [Relation.UsesDefaultPolicy] &&
            Stated("POST /api/jobs") is [Relation.NoAuthorizationMetadata], "Unnamed policy and absent metadata stay distinct");
        Assert("Client role scope", declarations.Count(e => e.Kind == Kind.Role && e.Name == "order.read") == 2 &&
            role.Scope == "shop/orders-api" && role.Name == "order.read" && assignment.Subject.Kind == Kind.Principal,
            "Only the orders client role is assigned");
        Assert("Policy and role with the same name", Find(Kind.Policy, role.Name) != role &&
            !facts.Any(f => f.Subject == get && f.Target?.Kind == Kind.Role), "No inferred grant");
        Assert("Shared service", facts.Where(f => f.Subject == service && f.Relation == Relation.Exists)
            .Select(f => f.Origin.Provider).Distinct().Order().SequenceEqual([api, Provider.Wolverine]),
            "Both service origins preserved");

        var original = Wire.Write(baseline);
        var observation = Messaging.Project(baseline);
        var allowed = Policy.Evaluate(contracts, observation);
        Contract[] differentOwner = [contracts.Single() with { Owner = "inventory" }];
        var forbidden = Policy.Evaluate(differentOwner, observation);
        Assert("One graph with two owner rules", allowed.Verdict == "Pass" && forbidden.Verdict == "Block" &&
            forbidden.Findings.Any(f => f.Code == "WrongPublisher") && Wire.Write(baseline) == original,
            "Changing only the contract changed Pass to Block");
        Assert("Structural identity with delimiters",
            new Entity(Kind.Resource, "a/b", "c") != new Entity(Kind.Resource, "a", "b/c"),
            "Scope and name remain separate");

        var inferred = binding with { Origin = binding.Origin with { Confidence = Confidence.Inferred } };
        var noBinding = Drop(f => f == binding);
        var secondHandler = facts.Single(f => f.Subject == post && f.Relation == Relation.HandledBy).Target;
        Evaluate("Only inferred handler", noBinding with { Facts = [.. noBinding.Facts, inferred] },
            Quality.Review, "InferredOnly");
        Evaluate("Observed handler corroborates inference", Add(inferred), Quality.Complete);
        Evaluate("Two handlers for one endpoint", Add(binding with { Target = secondHandler }),
            Quality.Review, "AmbiguousTarget");
        Evaluate("Missing handler mapping", noBinding, Quality.Review, "MissingRelation");
        Evaluate("Endpoint without authorization evidence", Drop(f => f.Subject == post && Model.Authorization(f.Relation)),
            Quality.Review, "UnknownAuthorization");
        Evaluate("Conflicting authorization evidence", Add(binding with { Relation = Relation.NoAuthorizationMetadata, Target = null }),
            Quality.Review, "ConflictingAuthorization");
        Evaluate("Dangling role assignment", Add(assignment with { Target = role with { Name = "unknown" } }),
            Quality.Review, "UnknownTarget");
        Evaluate("Dangling principal", Drop(f => f.Subject == assignment.Subject && f.Relation == Relation.Exists),
            Quality.Review, "UnknownSubject");
        Evaluate("Missing receiver status", Drop(f => f == recipient), Quality.Review, "UnknownDelivery");
        Evaluate("Contradictory receipt", Add(recipient with { Relation = Relation.Retained, Target = null,
            Origin = recipient.Origin with { Provider = Provider.RabbitMq } }),
            Quality.Review, "ConflictingDelivery");
        Evaluate("Partial application inventory", ChangeSource(api, Coverage.Partial), Quality.Review, "Partial");
        var noRealm = Drop(f => f.Origin.Provider == kc);
        Evaluate("Empty realm inventory", noRealm, Quality.Review, "EmptySource");
        Evaluate("Unavailable realm", noRealm with { Sources = ChangeSource(kc, Coverage.Unavailable).Sources },
            Quality.Review, "Unavailable");
        var withoutKc = baseline.Sources.Where(s => s.Provider != kc).ToArray();
        Evaluate("Missing provider", noRealm with { Sources = withoutKc }, Quality.Review, "MissingSource");
        var webOnly = new Graph(baseline.Schema, "web-only", [api], [new(api, Coverage.Complete)],
            facts.Where(f => f.Origin.Provider == api).ToArray());
        Evaluate("Application with one expected provider", webOnly, Quality.Complete);
        Evaluate("Provider outside the expected list", baseline with
            { Expected = baseline.Expected.Where(p => p != kc).ToArray() }, Quality.Review, "UnexpectedSource");
        Evaluate("Handler reported by RabbitMQ", noBinding with { Facts = [.. noBinding.Facts, binding with
            { Origin = recipient.Origin with { Provider = Provider.RabbitMq } }] }, Quality.CheckFailed, "ProviderMismatch");
        Evaluate("Unattributed provider", baseline with { Sources = withoutKc }, Quality.CheckFailed, "MissingSource");
        Evaluate("Unavailable provider emits facts", ChangeSource(kc, Coverage.Unavailable),
            Quality.CheckFailed, "UnavailableWithFacts");
        Evaluate("Duplicate source report", baseline with { Sources = [.. baseline.Sources, baseline.Sources[0]] },
            Quality.CheckFailed, "DuplicateSource");
        Evaluate("Endpoint assigned a role directly", Add(assignment with { Subject = get }),
            Quality.CheckFailed, "InvalidShape");
        Evaluate("Malformed input with incomplete coverage", ChangeSource(api, Coverage.Partial) with
            { Facts = [.. facts, assignment with { Subject = get }] }, Quality.CheckFailed, "InvalidShape", "Partial");

        var inferredAndObserved = Wire.Normalize(Add(inferred));
        Assert("Preserve both confidence levels", inferredAndObserved.Facts.Count(f => f.Subject == get &&
            f.Relation == Relation.HandledBy) == 2 &&
            Wire.Inspect(inferredAndObserved).Relations == Wire.Inspect(baseline).Relations,
            "Two observations of one relation");
        Reject("Unknown schema version", () => Wire.Inspect(baseline with { Schema = "ch.discovery/2" }));
        Reject("Empty scope", () => Wire.Inspect(Add(assignment with { Subject = get with { Scope = " " } })));
        Reject("Missing locator", () => Wire.Inspect(Add(binding with { Origin = binding.Origin with { Locator = "" } })));
        Reject("Unsafe source path", () => Wire.Inspect(Add(binding with { Origin = binding.Origin with { File = "../a.cs" } })));
        Reject("Malformed JSON pointer", () => Wire.Inspect(Add(assignment with { Origin = assignment.Origin with { Locator = "/roles/~2" } })));
        Reject("Empty provider list", () => Wire.Inspect(baseline with { Expected = [] }));
        var other = facts.Single(f => f.Relation == Relation.Defines && f.Target!.Scope == "shop/reports-api");
        Reject("Role location under another client", () => verifyLocations([assignment with { Origin = other.Origin }]));
        var postOrigin = facts.First(f => f.Subject == post && f.Relation == Relation.HandledBy).Origin;
        Reject("Handler location on another route", () => verifyLocations([binding with { Origin = postOrigin }]));
        var seen = example.Observation;
        Reject("Repeated receipt on one queue", () => Messaging.Collect(seen with { Receipts = [.. seen.Receipts, .. seen.Receipts] }, 0));
        var wire = Wire.Write(baseline);
        Reject("Unexpected policy payload", () => Wire.Read<Graph>(wire.Insert(1, "\"expected\":true,")));
        Reject("Duplicate JSON property", () => Wire.Read<Graph>(wire.Insert(1, "\"dataset\":\"other\",")));
        Reject("Unknown relation", () => Wire.Read<Graph>(wire.Replace("\"HandledBy\"", "\"Grants\"")));
        Reject("Numeric confidence", () => Wire.Read<Graph>(wire.Replace("\"Observed\"", "0")));
        Reject("Unexpected client secret", () => RealmSample.Read(realm.Replace("\"clientId\":", "\"secret\":\"test-only\",\"clientId\":")));
        return results.ToArray();
    }
}

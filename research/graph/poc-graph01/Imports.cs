using System.Text.Json;
using System.Text.Json.Serialization;

namespace ArchitectureGraph;

// Project two existing reports into the shared graph without weakening either producer's rules.
internal static class Imports
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true
    };

    public static Document Read(string provider, byte[] bytes, string dataset, string revision)
    {
        var capture = new Capture();
        bool complete = provider switch
        {
            "14o" => capture.Calls(JsonSerializer.Deserialize<Report>(bytes, Options)
                ?? throw new InvalidDataException("Missing coverage")),
            "ddd" => capture.Ownership(JsonSerializer.Deserialize<Discovery>(bytes, Options)
                ?? throw new InvalidDataException("Missing ownership")),
            _ => throw new InvalidDataException("Unknown provider")
        };
        return new(dataset, revision, complete, capture.Nodes.ToArray(), capture.Edges.ToArray());
    }

    private sealed record Report(bool Complete, Project[] Coverage, Witness[] Paths);
    private sealed record Project(string Name, string[] References, bool Evaluated, string Restore,
        bool Build, int Errors, int Files, int Unbound, Call[] CrossCalls, Call[] Effects);
    private sealed record Witness(string Source, string Target, Call[] Steps);
    private sealed record Call(string Caller, string Target, Site Site, bool? Traversable = null);
    private sealed record Site(string File, int Line, int Column, string Member);
    private sealed record Discovery(string Schema, OwnershipEdge[] Ownership, Entity[]? Entities = null);
    private sealed record Entity(string Type);
    private sealed record OwnershipEdge(Link Link, string Role, Observation[] Evidence);
    private sealed record Link(string Owner, string Collection, string Child);
    private sealed record Observation(Link Link, string Kind, string Detail, string File, int Line, int Column);

    private static IEnumerable<T> Items<T>(T[] items) where T : class =>
        items.Select(item => item ?? throw new InvalidDataException("Null observation"));

    private sealed class Capture
    {
        public HashSet<Node> Nodes { get; } = [];
        public List<Edge> Edges { get; } = [];

        void Add(Node from, Relation relation, Node to, Origin origin)
        {
            Nodes.Add(from);
            Nodes.Add(to);
            Edges.Add(new(from, relation, to, origin));
        }

        static Node Symbol(Kind kind, string symbol)
        {
            int slash = symbol.IndexOf('/');
            if (slash <= 0 || slash == symbol.Length - 1) throw new InvalidDataException("Unscoped symbol");
            return new(kind, symbol[..slash], symbol[(slash + 1)..]);
        }

        public bool Calls(Report report)
        {
            var projects = Items(report.Coverage).ToDictionary(p => p.Name, StringComparer.Ordinal);
            if (projects.Count == 0) throw new InvalidDataException("Empty coverage");
            Node Method(string id)
            {
                var node = Symbol(Kind.Method, id);
                if (!projects.ContainsKey(node.Scope)) throw new InvalidDataException("Unknown project");
                return node;
            }

            void Record(Call call, bool effect, Confidence status)
            {
                var s = call.Site;
                if (effect && call.Target is not ("id" or "clock" or "io"))
                    throw new InvalidDataException("Unknown effect");
                var target = effect ? new Node(Kind.Effect, "14o", call.Target) : Method(call.Target);
                Add(Method(call.Caller), effect ? Relation.HasEffect : Relation.Calls, target,
                    new("14o", s.File, $"L{s.Line}:{s.Column}", status, s.Member));
            }

            var complete = report.Complete;
            var remote = new HashSet<Call>();
            var effects = new HashSet<Call>();
            for (int i = 0; i < report.Coverage.Length; i++)
            {
                var p = report.Coverage[i];
                var project = new Node(Kind.Project, "solution", p.Name);
                Nodes.Add(project);
                for (int j = 0; j < p.References.Length; j++)
                {
                    var name = p.References[j] ?? throw new InvalidDataException("Null reference");
                    var known = projects.ContainsKey(name);
                    Add(project, Relation.DependsOn, new(Kind.Project, known ? "solution" : "external", name),
                        new("14o", "report.json", $"/coverage/{i}/references/{j}",
                            known ? Confidence.Observed : Confidence.Unresolved, "project-reference"));
                }
                if (!p.Evaluated || !p.Build || p.Restore != "ok" || p.Errors != 0 || p.Files <= 0 ||
                    p.Unbound != 0 || !p.References.All(projects.ContainsKey)) complete = false;
                foreach (var call in Items(p.CrossCalls).Concat(Items(p.Effects)))
                    if (Method(call.Caller).Scope != p.Name) throw new InvalidDataException("Wrong caller scope");
                foreach (var call in Items(p.CrossCalls))
                {
                    if (Method(call.Target).Scope == p.Name) throw new InvalidDataException("Expected remote call");
                    remote.Add(call);
                }
                foreach (var effect in Items(p.Effects))
                {
                    effects.Add(effect);
                    Record(effect, true, effect.Traversable == false ? Confidence.Unresolved : Confidence.Observed);
                }
            }
            // Older 14O reports omit dispatch metadata. Only a validated witness establishes
            // that the producer allowed traversal through that exact remote site.
            var witnessed = new HashSet<Call>();
            foreach (var path in Items(report.Paths))
            {
                var caller = path.Source;
                if (path.Steps.Length < 2 || !remote.Contains(path.Steps[0]) || !effects.Contains(path.Steps[^1]))
                    throw new InvalidDataException("Witness endpoints missing from inventory");
                foreach (var call in Items(path.Steps))
                {
                    if (call.Caller != caller) throw new InvalidDataException("Disconnected witness");
                    if (call.Traversable == false) throw new InvalidDataException("Non-traversable witness step");
                    if (call.Target != path.Target)
                    {
                        if (Method(call.Caller).Scope == Method(call.Target).Scope)
                            Record(call, false, Confidence.Observed);
                        else if (!remote.Contains(call))
                            throw new InvalidDataException("Witness step missing from cross-project inventory");
                        else
                            witnessed.Add(call);
                    }
                    caller = call.Target;
                }
                if (caller != path.Target || path.Target is not ("id" or "io" or "clock"))
                    throw new InvalidDataException("Bad witness target");
            }
            foreach (var call in remote)
            {
                var traversable = call.Traversable ?? witnessed.Contains(call);
                Record(call, false, traversable ? Confidence.Observed : Confidence.Unresolved);
            }
            return complete;
        }

        public bool Ownership(Discovery data)
        {
            if (data.Schema != "ch.ddd.discovery/1") throw new InvalidDataException("Unknown DDD schema");
            foreach (var entity in Items(data.Entities ?? []))
                Nodes.Add(Symbol(Kind.Type, entity.Type));
            foreach (var row in Items(data.Ownership))
            {
                var status = row.Role switch
                {
                    "Child" => Confidence.Inferred,
                    "Unresolved" => Confidence.Unresolved,
                    _ => throw new InvalidDataException("Unknown ownership role")
                };
                var link = row.Link;
                if (string.IsNullOrWhiteSpace(link.Collection) || !Items(row.Evidence).Any(s => s.Kind == "collection"))
                    throw new InvalidDataException("Missing collection");
                foreach (var site in Items(row.Evidence))
                {
                    if (site.Link != link) throw new InvalidDataException("Mismatched ownership evidence");
                    Add(Symbol(Kind.Type, link.Owner), Relation.Owns, Symbol(Kind.Type, link.Child),
                        new("ddd06d", site.File, $"L{site.Line}:{site.Column}", status, link.Collection + "/" + site.Kind + "/" + site.Detail));
                }
            }
            // A collection scan alone cannot establish a complete ownership model.
            return false;
        }
    }
}

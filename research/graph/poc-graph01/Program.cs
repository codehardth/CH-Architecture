using System.Collections.Immutable;
using System.Text.Json;
using ArchitectureGraph;

try
{
    object output = args switch
    {
        ["profile", var file, var queries, var samples] => Profile.Measure(file,
            Codec.Read<Query[]>(File.ReadAllText(queries)), int.Parse(samples)),
        ["pack", var file] => Codec.Pack(Codec.Read<Document>(File.ReadAllText(file))),
        ["unpack", var file] => Codec.Load(File.ReadAllText(file)).Graph,
        ["join", var a, var b] => Codec.Join(Codec.Load(File.ReadAllText(a)), Codec.Load(File.ReadAllText(b))),
        ["query", var file, var queries] => QueryRunner.Execute(Codec.Load(File.ReadAllText(file)),
            Codec.Read<Query[]>(File.ReadAllText(queries))),
        ["import", var provider, var file, var dataset, var revision] =>
            Codec.Pack(Imports.Read(provider, File.ReadAllBytes(file), dataset, revision)),
        _ => throw new ArgumentException("profile SNAPSHOT QUERIES SAMPLES | pack INPUT | unpack SNAPSHOT | join LEFT RIGHT | query SNAPSHOT QUERIES | import 14o|ddd FILE DATASET REVISION")
    };
    Console.WriteLine(Codec.Write(output));
    return 0;
}
catch (Exception e) when (e is IOException or InvalidDataException or JsonException or ArgumentException or
    InvalidOperationException or KeyNotFoundException or FormatException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(e.Message);
    return 2;
}

internal sealed record Query(Node Start, string[] Pattern, int MaxDepth);

internal static class QueryRunner
{
    static Step Parse(string token)
    {
        if (string.IsNullOrEmpty(token)) throw new InvalidDataException("Empty step");
        bool reverse = token.StartsWith('<'), repeat = token.EndsWith('+');
        var name = token[(reverse ? 1 : 0)..(repeat ? ^1 : ^0)];
        if (!Enum.TryParse<Relation>(name, out var relation) || !Enum.IsDefined(relation) || relation.ToString() != name)
            throw new InvalidDataException("Unknown relation");
        return new(relation, reverse, repeat);
    }

    public static object Execute(Snapshot snapshot, Query[] queries) => Prepare(snapshot)(queries);

    public static Func<Query[], Output> Prepare(Snapshot snapshot)
    {
        var data = snapshot.Graph;
        var nodes = data.Nodes.Select((node, i) => (node, i)).ToDictionary(x => x.node, x => x.i);
        var outgoing = data.Nodes.Select(_ => new List<Arc>()).ToArray();
        var incoming = data.Nodes.Select(_ => new List<Arc>()).ToArray();
        for (int i = 0; i < data.Edges.Length; i++)
        {
            var edge = data.Edges[i];
            int a = nodes[edge.From], b = nodes[edge.To];
            outgoing[a].Add(new(i, b, edge.Relation, edge.Origin.Status));
            incoming[b].Add(new(i, a, edge.Relation, edge.Origin.Status));
        }
        var index = new ArchitectureGraph.Index(outgoing.Select(x => x.ToImmutableArray()).ToImmutableArray(),
            incoming.Select(x => x.ToImmutableArray()).ToImmutableArray());
        return queries =>
        {
            if (queries.Length == 0) throw new InvalidDataException("No queries");
            var results = queries.Select(q =>
            {
                if (q is null || !nodes.TryGetValue(q.Start, out var start) ||
                    q.Pattern.Length is < 1 or > 64 || q.MaxDepth is < 1 or > 128)
                    throw new InvalidDataException("Unknown start or invalid query bounds");
                var search = Traversal.Find(index, start, q.Pattern.Select(Parse).ToImmutableArray(), q.MaxDepth);
                return new Row(q, search.Truncated, search.Matches.Select(m => new Result(data.Nodes[m.End],
                    m.Review, m.Edges.Select(i => data.Edges[i]).ToArray())).ToArray());
            }).ToArray();
            return new Output(snapshot.Sha256, data.Dataset, data.Revision, data.Complete, results);
        };
    }

    internal sealed record Result(Node End, bool Review, Edge[] Path);
    internal sealed record Row(Query Query, bool Truncated, Result[] Matches);
    internal sealed record Output(string Sha256, string Dataset, string Revision, bool Complete, Row[] Results);
}

using Discovery;
using Drift;
using System.Text.Json;

public static class Graphs
{
    public static readonly Provider[] Required =
        [Provider.AspNetCore, Provider.Keycloak, Provider.RabbitMq, Provider.Wolverine];

    // A candidate cannot redefine which providers the study expects.
    private static Snapshot Capture(Graph raw, string revision)
    {
        var g = Wire.Normalize(raw);
        if (!g.Expected.SequenceEqual(Required)) throw new InvalidDataException("Scope");
        var report = Wire.Inspect(g);
        if (report.Quality == Quality.CheckFailed) throw new InvalidDataException("Invalid graph");
        var sources = Required.Select(p => new Drift.Source(p.ToString(),
            g.Sources.Any(s => s.Provider == p && s.Coverage == Coverage.Complete) &&
            g.Facts.Any(f => f.Origin.Provider == p))).ToArray();
        static string Id(Entity? entity) => entity == null ? "-" :
            JsonSerializer.Serialize(new[] { entity.Kind.ToString(), entity.Scope, entity.Name });
        return new(g.Dataset, revision, sources,
            g.Facts.Select(f => new Drift.Fact(
                new(f.Origin.Provider.ToString(), Id(f.Subject), f.Relation.ToString(), Id(f.Target)),
                f.Origin.File + "#" + f.Origin.Locator, f.Origin.Confidence == Confidence.Observed)).ToArray(),
            report.Issues.Select(x => x.Code).ToArray());
    }

    public static Delta Compare(Graph a, Graph b)
    {
        try { return Evolution.Compare(Capture(a, "base"), Capture(b, "candidate")); }
        catch (InvalidDataException) { return new("CheckFailed", [], ["InvalidGraph"]); }
    }
}

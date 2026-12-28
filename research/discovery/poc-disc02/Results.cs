using System.Text;
using static Checks;

public static class Results
{
    public static void Save(bool write, Graph graph, Evidence[] rows, Probe[] profiles, Control[] controls)
    {
        var total = rows.Length * profiles.Length * 2;
        var changed = rows.Where(x => !x.FallbackOff.Status.SequenceEqual(x.FallbackOn.Status)).ToArray();
        var differences = rows.Sum(x => x.FallbackOff.Status.Zip(x.FallbackOn.Status).Count(pair => pair.First != pair.Second));
        Require(changed.Select(x => x.Route.Key).SequenceEqual(["GET /api/profile/info", "GET /info"]) &&
            differences == 18, "only bare routes change access");
        var report = new
        {
            provider = "AspNetCore",
            source = FixtureSource.Path,
            profiles,
            total,
            differences,
            endpoints = rows.Select(e => new
            {
                e.Route.Key, e.Route.Handler, e.Route.Controller, e.Route.Anonymous, e.Source,
                e.FallbackOff, e.FallbackOn
            }),
            controls
        };

        var summary = new StringBuilder();
        void Line(string line = "") => summary.AppendLine(line);
        Line("# POC-DISC02 · Endpoint discovery results");
        Line();
        Line("[Experiment](../README.md) · [Fixture](../AppRoutes.cs) · [DISC01 graph](graph.json) · [All HTTP results](evidence.json)");
        Line();
        Line($"The middleware matched all {total} expected statuses across {rows.Length} method and route pairs, " +
            $"{profiles.Length} caller profiles and two fallback settings. Enabling fallback changed " +
            $"{differences} responses on {changed.Length} routes. The declaration graph stayed byte-identical.");
        Line();
        Line("Each status pair shows fallback **off → on** for the same caller. Signed means authenticated without claims. " +
            "The declaration column keeps inherited rules even when anonymous access bypasses them.");
        Line();
        Line("| Route | Declarations | Selected with fallback on | AllowAnonymous | Anonymous caller | Signed caller |");
        Line("|---|---|---|---|---|---|");
        foreach (var e in rows)
        {
            var declarations = string.Join(" + ", e.Source.Rules.Select(d => $"{d.Layer} {d.Policy ?? "default"}"));
            string Pair(int i) => $"{e.FallbackOff.Status[i]} → {e.FallbackOn.Status[i]}";
            Line($"| `{e.Route.Key}` | {(declarations.Length == 0 ? "—" : declarations)} | {e.FallbackOn.Selected} | " +
                $"{(e.Route.Anonymous ? "Yes" : "No")} | {Pair(0)} | {Pair(1)} |");
        }
        Line();
        Line("## Controls");
        Line();
        Line("| Test | Observed result |");
        Line("|---|---|");
        foreach (var c in controls) Line($"| {c.Case} | {c.Result} |");

        if (write) Directory.CreateDirectory("results");
        void Compare(string name, string content)
        {
            var path = Path.Combine("results", name);
            if (write) File.WriteAllText(path, content);
            Require(File.ReadAllText(path).ReplaceLineEndings("\n") == content, $"stale snapshot {path}");
        }
        Compare("graph.json", Wire.Write(graph));
        Compare("evidence.json", Wire.Write(report));
        Compare("outcomes.md", summary.ToString().ReplaceLineEndings("\n"));
        Console.WriteLine($"Verified {rows.Length} routes, {total} requests, {controls.Length} controls and the DISC01 graph.");
    }
}

using static Checks;

if (args is not (["--check"] or ["--write"]))
{
    Console.Error.WriteLine("Use --check or --write");
    return 2;
}

var profiles = Profiles();
var code = File.ReadAllText("AppRoutes.cs");
var source = new FixtureSource(code);
await using var disabled = new Harness(false);
await using var enabled = new Harness(true);
var (off, first) = await Measure(disabled, false, source, profiles);
var (on, second) = await Measure(enabled, true, source, profiles);
var (graph, omitted) = Projection.Create(on, source);
Require(omitted.Length == 0, "complete fixture export");
Require(Wire.Write(graph) == Wire.Write(Projection.Create(off.Reverse().ToArray(), source).Graph), "stable declarations");
var evidence = on.Select((entry, i) => new Evidence(entry.Route, source.Resolve(entry.Route), first[i], second[i])).ToArray();
VerifyGraph(graph, evidence);
var controls = await Controls.Run(enabled, on, source, code);
Results.Save(args[0] == "--write", graph, evidence, profiles, controls);
return 0;

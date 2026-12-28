using AuthorizationCoverage;
using AuthorizationCoverage.AspNetCore;

if (args is ["--keycloak"]) return await KeycloakProbe.Verify();
if (args is ["--check"] or ["--write"])
{
    await Experiment.Run(args[0] == "--write");
    return 0;
}
if (args is not ([] or ["--conventions", _]))
{
    Console.Error.WriteLine("Use no arguments, --conventions <file>, --check or --write");
    return 2;
}

Expectations? rules = null;
if (args is ["--conventions", var path])
{
    try
    {
        rules = ConventionFile.Parse(File.ReadAllText(path), DateOnly.FromDateTime(DateTime.UtcNow));
    }
    catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
    {
        Console.WriteLine("""{"verdict":"CheckFailed","code":"InvalidConventions"}""");
        return 2;
    }
}
using var keys = new Profiles();
await using var app = new Sample(Profiles.Issuer, keys.Keys, fallback: true);
var snapshot = await app.Discover();
Console.Write(Experiment.Json(new { snapshot, report = Coverage.Evaluate(snapshot, rules) }));
return 0;

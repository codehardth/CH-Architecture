using Realms;
using System.Text.Json;

if (args is ["--inspect"] or ["--verify-export"])
{
    try
    {
        var data = RealmReader.Read(Console.In.ReadToEnd());
        var quality = Assessment.Level(Assessment.Check(data));
        if (args[0] == "--verify-export")
        {
            var expected = RealmReader.Read(File.ReadAllText("fixtures/realm.json"));
            var app = Projection.Application(data);
            if (Projection.Semantic(app) != Projection.Semantic(expected) || Assessment.Check(app).Length != 0 ||
                quality == Quality.CheckFailed) throw new InvalidDataException();
            Console.Write(Wire.Write(new { applicationMatches = true, application = Summary(app), realm = Summary(data) }));
            return 0;
        }
        Console.Write(Wire.Write(Summary(data)));
        return quality switch { Quality.Complete => 0, Quality.Review => 3, _ => 2 };
    }
    catch (Exception ex) when (ex is JsonException or InvalidDataException or InvalidOperationException or
        KeyNotFoundException or IOException or ArgumentException)
    {
        // No values, keys, paths, rejected JSON or exception messages on the stdin interfaces.
        Console.WriteLine("""{"quality":"CheckFailed","issues":[{"code":"InvalidInputOrMismatch","count":1}]}""");
        return 2;
    }
}
if (args is ["--check"] or ["--write"])
{
    Experiment.Run(args[0] == "--write");
    return 0;
}
Console.Error.WriteLine("Use --check, --write, --inspect or --verify-export");
return 2;

static object Summary(Inventory data)
{
    var issues = Assessment.Check(data);
    return new
    {
        quality = Assessment.Level(issues),
        clients = data.Items.Count(i => i.Key.Kind == TypeOfItem.Client),
        realmRoles = data.Items.Count(i => i.Key.Kind == TypeOfItem.RealmRole),
        clientRoles = data.Items.Count(i => i.Key.Kind == TypeOfItem.ClientRole),
        clientScopes = data.Items.Count(i => i.Key.Kind == TypeOfItem.ClientScope),
        links = data.Links.Length,
        mappers = data.Mappers.Length,
        issues = issues.Select(i => new { i.Code, i.Count }).ToArray()
    };
}

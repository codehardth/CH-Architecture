using Matching;
using System.Text.Json;
using System.Text;
using Mq = Adapters;

public static class Study07
{
    private static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidDataException("Unexpected " + name);
    }

    public static void Run(bool write)
    {
        var list = new List<object>();
        var outcomes = new StringBuilder();
        outcomes.AppendLine("# DISC07 · Cross-source matching");
        outcomes.AppendLine();
        outcomes.AppendLine("[Method](../README.md) · [Inputs and partners](evidence.json)");
        outcomes.AppendLine();
        outcomes.AppendLine("| Comparison | Needs | Linked | Review | Block | Unused offers |");
        outcomes.AppendLine("|---|---:|---:|---:|---:|---:|");
        var total = 0;
        var controls = Controls.Codes();
        Matching.Report Check(Batch input)
        {
            var result = Match.Join(input);
            var reverse = Match.Join(input with { Needs = input.Needs.Reverse().ToArray(), Offers = input.Offers.Reverse().ToArray() });
            Require(Wire.Write(result) == Wire.Write(reverse), "order dependence");
            Require(result.Rows.Length == input.Needs.Length &&
                result.Rows.SelectMany(x => x.Partners).Concat(result.Unused).Distinct().Count() == input.Offers.Length,
                "unaccounted input");
            total += input.Needs.Length;
            list.Add(new { input, result });
            int Count(Level l) => result.Rows.Count(r => r.Level == l);
            outcomes.AppendLine($"| {input.Snapshot} | {result.Rows.Length} | {Count(Level.Pass)} | " +
                $"{Count(Level.Review)} | {Count(Level.Block)} | {result.Unused.Length} |");
            return result;
        }

        var realmText = File.ReadAllText("../poc-disc03/fixtures/realm.json");
        var realm = RealmReader.Read(realmText);
        var policy = Study.PolicyFile.Parse(File.ReadAllText("../poc-disc06/http.yaml"), Resolution.Domain.Http);
        using var iam = JsonDocument.Parse(File.ReadAllText("../../iam/poc-iam02/results/evidence.json"));
        var runs = iam.RootElement.GetProperty("runs").EnumerateArray().ToArray();
        Require(runs.Length == 3, "HTTP runs");
        for (int i = 0; i < runs.Length; i++)
        {
            var routes = runs[i].GetProperty("rows").EnumerateArray()
                .Select(r => Wire.Read<AuthorizationCoverage.Evidence>(r.GetProperty("route").GetRawText())).ToArray();
            var decisions = Resolution.Resolver.Run(Study.Capture.Http("shop", new(routes, [])), policy, new(2027, 3, 31));
            var batch = Catalog.Api($"IAM02 run {i + 1}", decisions, realm, "ch-web", "ch-orders", "permission");
            var result = Check(batch);
            Require(result.Rows.Length == 9 && result.Rows.Count(x => x.Partners.Length == 1) == 2 &&
                result.Rows.Count(x => x.Code == "ClaimPathMismatch") == (i == 2 ? 2 : 1) &&
                result.Rows.Count(x => x.Code == "PermissionIsOptional") == (i == 2 ? 0 : 1), "claim path");
            if (i != 2) continue;
            var text = realmText.Replace("orders_access.roles", "permission", StringComparison.Ordinal);
            var corrected = RealmReader.Read(text);
            var direct = Catalog.Api("Direct claim control", decisions, corrected, "ch-web", "ch-orders", "permission");
            var directResult = Check(direct);
            controls += Controls.Upstream(routes, policy, text) + Controls.Roles(text);
            Require(directResult.Rows.Count(x => x.Level == Level.Pass) == 2, "direct role path");
            var scoped = direct.Offers.Single(o => o.Key.Name == "order.read" && o.Key.Owner == "ch-orders");
            var noRole = direct with { Snapshot = "Wrong namespace", Catalog = "Wrong namespace",
                Offers = direct.Offers.Where(o => o != scoped).ToArray() };
            Require(Check(noRole).Rows.Count(r => r.Code == "Missing") == directResult.Rows.Count(r => r.Code == "Missing") + 1,
                "role namespace");
        }

        var messages = Wire.Read<Mq.Observation[]>(File.ReadAllText("../poc-disc05/results/evidence.json"));
        var stock = File.ReadAllText("fixtures/stock.json");
        var baseline = DefinitionReader.Read(stock);
        controls += Controls.Queues(messages[0], stock);
        Require(messages.Length == 17, "deployments");
        foreach (var (i, sample) in messages.Index())
        {
            var batch = Catalog.Messaging($"DISC05 [{i}] {sample.Engine} {sample.Scenario}", sample, baseline);
            var result = Check(batch);
            var expected = sample.Scenario switch
            {
                "moved queue" or "moved exchange" or "fanout" => "Missing",
                "temporary queue" => "DurabilityChanged",
                _ when sample.Engine == Mq.Engine.MassTransit => "IncompleteObservation",
                _ => "Linked"
            };
            Require(result.Rows.Count(r => r.Code == expected) == 1 &&
                result.Rows.Count(r => r.Code == "Unpublished") == 1, "delivery " + i);
        }
        var first = Catalog.Messaging("Topic counterexample", messages[0],
            DefinitionReader.Read(File.ReadAllText("../poc-disc04/fixtures/declared.json")));
        Require(Check(first).Rows.Any(x => x.Code == "Missing"), "empty key on topic exchange");
        var orphan = Catalog.Messaging("No listener", messages[0] with { Listeners = [], Receipts = [] }, baseline);
        Require(Check(orphan).Rows.Any(r => r.Code == "NoHandler" && r.Level == Level.Block), "orphan");
        Require(total == 85 && list.Count == 24, "case totals");
        Save("results/evidence.json", Wire.Write(list), write);
        Save("results/outcomes.md", outcomes.ToString().ReplaceLineEndings("\n"), write);
        Console.WriteLine($"Verified {list.Count} comparisons and {total} needs, retaining every offer, and {controls} controls.");
    }

    private static void Save(string path, string content, bool write)
    {
        if (write) File.WriteAllText(path, content);
        else Require(content == File.ReadAllText(path).ReplaceLineEndings("\n"), path);
    }
}

using Matching;
using R = Realms;
using A = Adapters;
using T = Topology;

public static class Catalog
{
    // A role name is a structural candidate only. The source client, active
    // scopes and mapper must also expose it under the API's claim name.
    public static Offer[] Roles(R.Inventory realm, string sender, string claim)
    {
        var client = new R.Key(R.TypeOfItem.Client, sender);
        var owners = realm.Links.Where(l => l.From == client && l.Relation == R.Relation.DefaultScope)
            .Select(l => l.To).Append(client).ToArray();
        var source = realm.Items.SingleOrDefault(x => x.Key == client);
        var mappers = realm.Mappers.Where(m => owners.Contains(m.Owner) && m.AccessToken == true).ToArray();
        // The reader records no claim name for other mapper types. A hard-coded claim, for example, can
        // supply the permission to an account that has no role at all.
        var unread = realm.Mappers.Any(m => owners.Contains(m.Owner) && m.AccessToken != false && m.Type is not
            ("oidc-audience-mapper" or "oidc-usermodel-client-role-mapper" or "oidc-usermodel-realm-role-mapper"));
        return realm.Items.Where(i => i.Key.Kind is R.TypeOfItem.ClientRole or R.TypeOfItem.RealmRole).Select(i =>
        {
            var name = i.Key.Client;
            var key = new Key(name == null ? Kind.RealmRole : Kind.ClientRole, realm.Realm, name ?? "", i.Key.Name);
            var target = realm.Items.SingleOrDefault(t => t.Key == new R.Key(R.TypeOfItem.Client, name ?? ""));
            var mapped = mappers.Where(m => m.Type == "oidc-usermodel-client-role-mapper" && m.Client == name).ToArray();
            var allowed = source?.FullScopeAllowed == true || realm.Links.Any(l =>
                owners.Contains(l.From) && l.Relation == R.Relation.RoleScope && l.To == i.Key);
            var reason = name == null ? "RealmRole" :
                realm.Enabled != true || target?.Enabled != true || source?.Enabled != true ? "InactiveClient" :
                !allowed ? "NotDirectlyScoped" :
                !mappers.Any(m => m.Type == "oidc-audience-mapper" && m.Client == name) ? "AudienceUnconfirmed" :
                mapped.Length != 1 ? "MapperUnresolved" :
                mapped[0].Claim != claim || !string.IsNullOrEmpty(mapped[0].RolePrefix) ? "ClaimPathMismatch" :
                unread || mapped[0].Multivalued != true || mapped[0].JsonType != "String" || mapped[0].UnreadSettings > 0 ||
                mappers.Count(m => m.Claim == claim) != 1 ? "ClaimShapeUnknown" : "DirectPath";
            return new Offer(i.Pointer, key, reason == "DirectPath" ? Level.Pass : Level.Review, reason);
        }).ToArray();
    }

    public static Batch Api(string id, Resolution.ResolutionReport decisions, R.Inventory realm, string sender,
        string owner, string claim)
    {
        var quality = R.Assessment.Level(R.Assessment.Check(realm));
        if (quality == R.Quality.CheckFailed || decisions.Level == Resolution.Level.CheckFailed)
            throw new InvalidDataException("Invalid upstream evidence");
        var needs = decisions.Decisions.Select((d, i) =>
        {
            var required = d.Applied == null ? d.Expected : null;
            var key = required == null ? null : new Key(Kind.ClientRole, "ch-disc03", owner, required);
            return new Need($"/rows/{i}/route", key, key == null && d.Result.Level == Resolution.Level.Pass
                ? Level.Review : Convert(d.Result.Level), d.Result.Code);
        }).ToList();
        // An unread route, an unused rule or an expired exception has no row of its own.
        needs.AddRange(decisions.Issues.Select((x, i) => new Need($"/issues/{i}", null, Convert(x.Level), x.Code)));
        needs.AddRange(decisions.Exceptions.Index().Where(x => x.Item.Level != Resolution.Level.Pass)
            .Select(x => new Need($"/exceptions/{x.Index}", null, Convert(x.Item.Level), x.Item.Status)));
        return new(id, id, quality == R.Quality.Complete, needs.ToArray(), Roles(realm, sender, claim));
    }

    private static Level Convert(Resolution.Level level) => level switch
    {
        Resolution.Level.Pass => Level.Pass,
        Resolution.Level.Review => Level.Review,
        Resolution.Level.Block => Level.Block,
        _ => Level.CheckFailed
    };

    public static Batch Messaging(string id, A.Observation sample, T.Inventory catalog)
    {
        var broker = T.Reconcile.Inspect(catalog);
        var observed = A.Analysis.Inspect(sample);
        if (broker.Verdict == T.Verdict.CheckFailed || observed.Verdict == A.Verdict.CheckFailed)
            throw new InvalidDataException("Invalid upstream evidence");
        var publication = sample.Published;
        var queues = T.Routing.Destinations(catalog, publication.Exchange, sample.RoutingKey);
        Key Address(string name) => new(Kind.Queue, "shop", publication.Exchange, name);
        var needs = sample.Listeners.Select((listener, i) =>
        {
            var active = listener.Contract == publication.Contract;
            var reason = !active ? "Unexercised" : observed.Changes.Length > 0 ? "DeliveryFinding" :
                observed.Gaps.Length > 0 ? "IncompleteObservation" : "Received";
            return new Need($"/listeners/{i}", active ? Address(listener.Queue) : null,
                reason == "DeliveryFinding" ? Level.Block : reason == "Received" ? Level.Pass : Level.Review, reason);
        }).ToList();
        if (!sample.Listeners.Any(l => l.Contract == publication.Contract))
            needs.Add(new("/published", null, observed.Changes.Length > 0 ? Level.Block : Level.Review, "NoHandler"));
        foreach (var (i, route) in sample.Routes.Index())
            if (route.Contract != publication.Contract)
                needs.Add(new($"/routes/{i}", null, Level.Review, "Unpublished"));
        var offers = catalog.Queues.Index().Where(x => queues.Contains(x.Item.Name)).Select(x =>
        {
            var prior = sample.Destinations.SingleOrDefault(d => d.Queue == x.Item.Name);
            var reason = prior == null ? "NoReceiptExpected" : prior.Durable != x.Item.Durable ? "DurabilityChanged" : "Reachable";
            return new Offer($"/queues/{x.Index}", Address(x.Item.Name) with { Space = catalog.Vhost },
                reason == "DurabilityChanged" ? Level.Block : reason == "Reachable" ? Level.Pass : Level.Review, reason);
        }).ToArray();
        return new(id, id, broker.Verdict == T.Verdict.Pass, needs.ToArray(), offers);
    }
}

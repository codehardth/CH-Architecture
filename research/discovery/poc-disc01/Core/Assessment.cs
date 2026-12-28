namespace Discovery;

// Adapters supply materialized values. Unresolved references stay in the graph.
public static class Assessment
{
    public static Quality Level(Issue[] issues) =>
        issues.Any(i => i.Level == Quality.CheckFailed) ? Quality.CheckFailed :
        issues.Length > 0 ? Quality.Review : Quality.Complete;

    public static Issue[] Check(Provider[] expected, Source[] sources, Fact[] facts)
    {
        Provider[] providers = [Provider.AspNetCore, Provider.Keycloak, Provider.RabbitMq, Provider.Wolverine];
        var coverage = providers.Select(provider =>
        {
            var reports = sources.Where(s => s.Provider == provider).ToArray();
            return Model.CoverageIssue(provider, expected.Any(p => p == provider), reports.Length, reports.FirstOrDefault()?.Coverage,
                facts.Count(f => f.Origin.Provider == provider));
        });
        var declared = facts.Where(f => f.Relation == Relation.Exists && f.Target == null)
            .Select(f => f.Subject).Distinct().ToArray();
        return coverage.Concat(facts.SelectMany(f => CheckFact(f, facts, declared)))
            .Concat(declared.SelectMany(node => CheckNode(node, facts)))
            .OfType<Issue>().Distinct().ToArray();
    }

    private static Issue?[] CheckFact(Fact f, Fact[] facts, Entity[] declared)
    {
        var inferred = f.Origin.Confidence == Confidence.Inferred &&
            !facts.Any(x => x.Subject == f.Subject && x.Relation == f.Relation && x.Target == f.Target
                && x.Origin.Confidence == Confidence.Observed);
        return [
            !Model.ValidShape(f) ? new(Quality.CheckFailed, "InvalidShape", f.Subject, f.Relation, f.Origin.Provider)
                : Model.CanReport(f.Origin.Provider, f.Subject.Kind, f.Relation) ? null
                : new(Quality.CheckFailed, "ProviderMismatch", f.Subject, f.Relation, f.Origin.Provider),
            declared.Any(x => x == f.Subject) ? null : new(Quality.Review, "UnknownSubject", f.Subject, f.Relation),
            f.Target is { } target && !declared.Any(x => x == target)
                ? new(Quality.Review, "UnknownTarget", target, f.Relation) : null,
            inferred ? new(Quality.Review, "InferredOnly", f.Subject, f.Relation) : null
        ];
    }

    private static Issue?[] CheckNode(Entity node, Fact[] facts)
    {
        var outgoing = facts.Where(f => f.Subject == node).ToArray();
        Relation[] relations = [Relation.HandledBy, Relation.PublishedBy, Relation.Carries,
            Relation.RoutedAs, Relation.DeliveryOf, Relation.AtQueue, Relation.ConsumedBy];
        var cardinality = relations.Select(relation =>
        {
            var values = outgoing.Where(f => f.Relation == relation).Select(f => f.Target).Distinct().Count();
            if (Model.Required(node.Kind, relation) && values == 0)
                return new Issue(Quality.Review, "MissingRelation", node, relation);
            if (Model.Singular(relation) && values > 1)
                return new Issue(Quality.Review, "AmbiguousTarget", node, relation);
            return null;
        });
        var consumed = outgoing.Any(f => f.Relation == Relation.ConsumedBy);
        var retained = outgoing.Any(f => f.Relation == Relation.Retained);
        var delivery = node.Kind == Kind.Delivery && consumed == retained
            ? new Issue(Quality.Review, consumed ? "ConflictingDelivery" : "UnknownDelivery", node) : null;
        return cardinality.Append(delivery).Append(CheckAuthorization(node, outgoing)).ToArray();
    }

    // An endpoint with no authorization metadata must say so. Silence means it was not collected.
    private static Issue? CheckAuthorization(Entity node, Fact[] outgoing)
    {
        if (node.Kind != Kind.Endpoint) return null;
        var stated = outgoing.Where(f => Model.Authorization(f.Relation)).Select(f => f.Relation).Distinct().ToArray();
        if (stated.Length == 0) return new(Quality.Review, "UnknownAuthorization", node);
        return stated.Length > 1 && stated.Any(x => x == Relation.NoAuthorizationMetadata)
            ? new(Quality.Review, "ConflictingAuthorization", node) : null;
    }
}

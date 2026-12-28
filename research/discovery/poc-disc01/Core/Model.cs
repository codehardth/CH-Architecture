namespace Discovery;

public enum Provider { AspNetCore, Keycloak, RabbitMq, Wolverine }
public enum Coverage { Complete, Partial, Unavailable }
public enum Confidence { Observed, Inferred }
public enum Kind
{
    Service, Endpoint, Handler, Resource, Policy, Client, Role, Principal,
    Publication, Message, RoutingKey, Queue, TopicFilter, Delivery
}

public enum Relation
{
    Exists, Exposes, HandledBy, Targets,
    UsesPolicy, UsesDefaultPolicy, Anonymous, NoAuthorizationMetadata,
    Defines, Assigned, PublishedBy, Carries, RoutedAs, BoundTo,
    DeliveryOf, AtQueue, ConsumedBy, Retained
}

// Structural identity avoids collisions between providers, tenants and names with punctuation.
public sealed record Entity(Kind Kind, string Scope, string Name);
public sealed record Source(Provider Provider, Coverage Coverage);
public sealed record Origin(Provider Provider, string File, string Locator, Confidence Confidence);
public sealed record Fact(Entity Subject, Relation Relation, Entity? Target, Origin Origin);

public enum Quality { Complete, Review, CheckFailed }
public sealed record Issue(Quality Level, string Code, Entity? Subject = null,
    Relation? Relation = null, Provider? Provider = null);

public static class Model
{
    public const string Schema = "ch.discovery/1";

    public static bool ValidShape(Fact fact) => (fact.Subject.Kind, fact.Relation, fact.Target?.Kind) switch
    {
        (_, Relation.Exists, null) => true,
        (Kind.Service, Relation.Exposes, Kind.Endpoint) => true,
        (Kind.Endpoint, Relation.HandledBy, Kind.Handler) => true,
        (Kind.Endpoint, Relation.Targets, Kind.Resource) => true,
        (Kind.Endpoint, Relation.UsesPolicy, Kind.Policy) => true,
        (Kind.Endpoint, Relation.UsesDefaultPolicy or Relation.Anonymous or Relation.NoAuthorizationMetadata, null) => true,
        (Kind.Client, Relation.Defines, Kind.Role) => true,
        (Kind.Principal, Relation.Assigned, Kind.Role) => true,
        (Kind.Publication, Relation.PublishedBy, Kind.Service) => true,
        (Kind.Publication, Relation.Carries, Kind.Message) => true,
        (Kind.Publication, Relation.RoutedAs, Kind.RoutingKey) => true,
        (Kind.Queue, Relation.BoundTo, Kind.TopicFilter) => true,
        (Kind.Delivery, Relation.DeliveryOf, Kind.Publication) => true,
        (Kind.Delivery, Relation.AtQueue, Kind.Queue) => true,
        (Kind.Delivery, Relation.ConsumedBy, Kind.Service) => true,
        (Kind.Delivery, Relation.Retained, null) => true,
        _ => false
    };

    // A provider can only report what it is able to see.
    public static bool CanReport(Provider provider, Kind subject, Relation relation) => (provider, relation) switch
    {
        (Provider.AspNetCore, Relation.Exists) =>
            subject is Kind.Service or Kind.Endpoint or Kind.Handler or Kind.Resource or Kind.Policy,
        (Provider.Keycloak, Relation.Exists) => subject is Kind.Client or Kind.Role or Kind.Principal,
        (Provider.RabbitMq, Relation.Exists) => subject is Kind.Queue or Kind.TopicFilter or Kind.Delivery,
        (Provider.Wolverine, Relation.Exists) => subject is Kind.Service or Kind.Publication or Kind.Message
            or Kind.RoutingKey or Kind.Queue or Kind.Delivery,
        (Provider.AspNetCore, Relation.Exposes or Relation.HandledBy or Relation.Targets) => true,
        (Provider.AspNetCore, _) => Authorization(relation),
        (Provider.Keycloak, Relation.Defines or Relation.Assigned) => true,
        (Provider.RabbitMq, Relation.BoundTo or Relation.Retained) => true,
        (Provider.Wolverine, Relation.PublishedBy or Relation.Carries or Relation.RoutedAs or Relation.ConsumedBy) => true,
        (Provider.RabbitMq or Provider.Wolverine, Relation.DeliveryOf or Relation.AtQueue) => true,
        _ => false
    };

    public static bool Authorization(Relation relation) => relation is Relation.UsesPolicy
        or Relation.UsesDefaultPolicy or Relation.Anonymous or Relation.NoAuthorizationMetadata;

    public static bool Singular(Relation relation) => relation is Relation.HandledBy
        or Relation.PublishedBy or Relation.Carries or Relation.RoutedAs
        or Relation.DeliveryOf or Relation.AtQueue or Relation.ConsumedBy;

    public static bool Required(Kind kind, Relation relation) => (kind, relation) switch
    {
        (Kind.Endpoint, Relation.HandledBy) => true,
        (Kind.Publication, Relation.PublishedBy or Relation.Carries or Relation.RoutedAs) => true,
        (Kind.Delivery, Relation.DeliveryOf or Relation.AtQueue) => true,
        _ => false
    };

    public static Issue? CoverageIssue(Provider provider, bool expected, int reports, Coverage? coverage, int facts)
    {
        if (reports == 0)
            return facts > 0 ? new(Quality.CheckFailed, "MissingSource", Provider: provider)
                : expected ? new(Quality.Review, "MissingSource", Provider: provider) : null;
        if (reports > 1) return new(Quality.CheckFailed, "DuplicateSource", Provider: provider);
        if (coverage == Coverage.Unavailable && facts > 0)
            return new(Quality.CheckFailed, "UnavailableWithFacts", Provider: provider);
        if (!expected) return new(Quality.Review, "UnexpectedSource", Provider: provider);
        return coverage switch
        {
            Coverage.Unavailable => new(Quality.Review, "Unavailable", Provider: provider),
            Coverage.Partial => new(Quality.Review, "Partial", Provider: provider),
            _ when facts == 0 => new(Quality.Review, "EmptySource", Provider: provider),
            _ => null
        };
    }
}

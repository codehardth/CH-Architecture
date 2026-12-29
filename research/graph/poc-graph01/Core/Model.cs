namespace ArchitectureGraph;

public enum Kind
{
    Project, BoundedContext, Type, AggregateRoot, Entity, ValueObject, DomainService,
    Method, Repository, DomainEvent, Handler, DatabaseTable, Transaction, Effect
}

public enum Relation
{
    DependsOn, Contains, Calls, HasEffect, Owns, Mutates, Persists, Raises,
    Handles, Reads, Writes, PartOfTransaction
}

public enum Confidence { Observed, Confirmed, Inferred, Unresolved }

// Structural keys are scoped to one dataset and revision. Never join on display names.
public sealed record Node(Kind Kind, string Scope, string Name);
public sealed record Origin(string Source, string File, string Locator, Confidence Status, string Detail);
public sealed record Edge(Node From, Relation Relation, Node To, Origin Origin);

public static class Model
{
    public static bool Valid(Kind from, Relation relation, Kind to) => (from, relation, to) switch
    {
        (Kind.Project, Relation.DependsOn, Kind.Project) => true,
        (Kind.BoundedContext, Relation.DependsOn, Kind.BoundedContext) => true,
        (Kind.Project, Relation.Contains, Kind.BoundedContext or Kind.Type or Kind.Method) => true,
        (Kind.BoundedContext, Relation.Contains, Kind.AggregateRoot or Kind.DomainService or Kind.Repository) => true,
        (Kind.AggregateRoot or Kind.Entity or Kind.DomainService or Kind.Repository or Kind.Handler,
            Relation.Contains, Kind.Method) => true,
        (Kind.Handler or Kind.Method, Relation.Calls, Kind.Method or Kind.Repository or Kind.DomainService) => true,
        (Kind.Method, Relation.HasEffect, Kind.Effect) => true,
        (Kind.Type, Relation.Owns, Kind.Type) => true,
        (Kind.AggregateRoot or Kind.Entity, Relation.Owns, Kind.Entity or Kind.ValueObject) => true,
        (Kind.Method, Relation.Mutates, Kind.Entity or Kind.AggregateRoot) => true,
        (Kind.Repository, Relation.Persists, Kind.AggregateRoot or Kind.Entity) => true,
        (Kind.AggregateRoot or Kind.Method, Relation.Raises, Kind.DomainEvent) => true,
        (Kind.Handler, Relation.Handles, Kind.DomainEvent) => true,
        (Kind.Method or Kind.Repository, Relation.Reads or Relation.Writes, Kind.DatabaseTable) => true,
        (Kind.Method or Kind.Repository, Relation.PartOfTransaction, Kind.Transaction) => true,
        _ => false
    };
}

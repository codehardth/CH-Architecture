using Domain;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
namespace Shop;

public sealed class NoIdentity : IAggregateRoot { }
public sealed class AlmostAggregateRoot { }
public sealed class Standard : AggregateRoot { }
public sealed class Custom : ICustom { }
public sealed class Indirect : IDerived { }
public sealed class Derived : CustomRoot { }
public sealed class Generic : IRoot<Guid> { }
public sealed class Ticket : Middle<Guid> { }
public sealed class Order : AggregateRoot<Guid>
{
    public Guid Id { get; init; }
    public int Units { get; private set; }
    public void Add() => Units++;
}
public interface IOrders { void Save(Order order); }
public sealed class WrongArity : AggregateRoot<Guid, int> { }
public sealed class Shared : IShared { }
public sealed record Money(decimal Amount) : IEquatable<Money>;
public sealed class Address : ValueObject { public string Street { get; init; } }
public sealed record View(Guid Id);
public sealed class Cart : Entity<int> { }
public sealed class Mapped { [Key] public Guid Code { get; init; } }
[Table("shipments")]
public sealed class Shipment { public string Code { get; init; } }
public sealed class Ledger
{
    public int Id { get; init; }
    int count;
    public void Increment() => count++;
}
public interface ILedgers { void Save(Ledger ledger); }

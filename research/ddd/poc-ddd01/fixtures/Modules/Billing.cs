using System;
using Shop.Sales.Domain;

namespace Shop.Billing.Domain;

public abstract class Entity(Guid id) { public Guid Id { get; } = id; }
public sealed class Invoice(Guid id) : Entity(id)
{
    public bool Paid { get; private set; }
    public void Pay()
    {
        if (Paid) throw new InvalidOperationException();
        Paid = true;
    }
}

public sealed record Order(Guid Id);
public interface IInvoices { void Save(Invoice invoice); }
public sealed class Receiver
{
    public void Handle(OrderPlaced message, IInvoices store)
    {
        store.Save(new Invoice(message.OrderId));
    }
}

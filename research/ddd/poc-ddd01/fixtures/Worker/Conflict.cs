using Shop.Sales.Domain;
using Shop.Billing.Domain;

namespace Shop.Shared;

public interface IArchive
{
    void Save(OrderPlaced item);
    void Save(Invoice invoice);
}

public interface IRelay { void Publish(OrderPlaced message); }

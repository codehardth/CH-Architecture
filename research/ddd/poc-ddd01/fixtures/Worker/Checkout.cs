using Shop.Sales.Domain;

namespace Shop.Sales.Application;

public sealed class Checkout
{
    public void Complete(Order order, IOrders store, IEvents bus)
    {
        store.Save(order);
        bus.Publish(new OrderPlaced(order.Id));
    }
}

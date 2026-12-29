using Sales;

namespace Shop;
public sealed class Checkout
{
    public void Run(Order order, IOrders repo)
    {
        order.Adjust(2);
        repo.Save(order);
        order.First.Change(4); // call
        order.First.Units++; // increment
        order.View[0].Units = 2; // wrapper-element
        order.Leaked.Clear(); // clear
        var alias = order.Leaked;
        alias.RemoveAt(0); // alias
        order.Snapshot[0] = new Line(); // detached
        order.Snapshot[0].Units = 5; // copied-reference
        order.First.Read();
        var temporary = new System.Collections.Generic.List<Line>();
        temporary.Clear();
    }
}

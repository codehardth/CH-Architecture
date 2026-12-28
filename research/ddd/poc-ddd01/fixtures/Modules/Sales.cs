using System;
using System.Collections.Generic;

namespace Shop.Sales.Domain;

public sealed class Order(Guid id)
{
    public Guid Id { get; } = id;
    readonly List<Line> lines = new();
    public void AddLine(Guid lineId, int units)
    {
        if (units <= 0) throw new ArgumentOutOfRangeException(nameof(units));
        lines.Add(new Line(lineId, units));
    }
}

public sealed record Line(Guid Id, int Units);
public sealed record OrderPlaced(Guid OrderId);
public interface IOrders { void Save(Order order); }
public interface IEvents { void Publish(OrderPlaced message); }

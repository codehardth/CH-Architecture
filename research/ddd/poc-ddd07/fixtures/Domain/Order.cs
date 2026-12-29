namespace Sales;

public interface IAggregateRoot { }
public sealed class Line
{
    public int Id { get; init; }
    public int Units { get; set; }
    public void Change(int units) => Units = units;
    public int Read() => Units;
    public static Line Create(int number) => new Line { Id = number };
}

public sealed class Order : IAggregateRoot
{
    public int Id { get; init; }
    private readonly List<Line> lines = new();
    public IReadOnlyList<Line> View => lines.AsReadOnly();
    public List<Line> Leaked => lines;
    public Line First => lines[0];
    public Line[] Snapshot => lines.ToArray();
    public Invoice Invoice { get; init; }
    public int ReceiptId { get; init; }
    public void Add(int number)
    {
        var item = Line.Create(number);
        lines.Add(item); // add
    }
    public void Adjust(int units) => lines[0].Change(units); // through-root
}

public sealed class Invoice : IAggregateRoot
{
    public int Id { get; init; }
    public bool Paid { get; private set; }
    public void Pay() => Paid = true;
}
public interface IOrders { void Save(Order order); }
public interface IInvoices { void Save(Invoice invoice); }

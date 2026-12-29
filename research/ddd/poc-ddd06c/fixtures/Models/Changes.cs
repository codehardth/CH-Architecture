namespace Shop;

public class Parent
{
    protected int _count;
    protected int Qty { get; set; }
    protected virtual int Virtual { get; set; }
    protected int Custom { set => _count = value; }
    protected static int shared;
    protected ref int Alias => ref _count;
}

public sealed class Child : Parent
{
    public int Value { get; set; }
    public Child Nested { get; set; }
    public void Change(Child other)
    {
        _count++;                           // inherited-field
        base.Qty += 1;                     // inherited-auto
        this.Value = 2;                    // direct
        Virtual = 3;                       // virtual
        Custom = 4;                        // custom
        Nested.Value = 5;                  // nested
        other.Qty++;                       // other
        var alias = this;
        alias.Value = 6;                   // local-alias
        shared = 7;                        // static
        Alias = 8;                         // ref-property
        Action delayed = () => _count++;   // capture
        void Later() => Qty++;             // local-function
        Qty = DateTime.UtcNow.Day;         // mixed
    }
}

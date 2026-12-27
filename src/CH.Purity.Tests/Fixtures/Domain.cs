using System.Collections.Immutable;
namespace Dp.Core;

public enum Method { Specific, Selective, EBidding }
public readonly record struct Money(decimal Amount)
{
    public static readonly Money Zero = new(0m);
    public static Money operator +(Money a, Money b) => new(a.Amount + b.Amount);
}
public sealed record Line(string Sku, int Qty, Money Price);
public sealed record Vendor(string TaxId, string Name, bool Blacklisted);
public sealed record Bid(Vendor Vendor, Money Price, DateTime SubmittedAt);
public sealed record Request(Guid Id, ImmutableArray<Line> Lines, DateTime CreatedAt, DateOnly? DueDate, string? Note);
public abstract record Result<T>
{
    public sealed record Ok(T Value) : Result<T>;
    public sealed record Fail(string Error) : Result<T>;
}
public sealed class Range(int from, int to)
{
    public void Deconstruct(out int start, out int end) { start = from; end = to; }
}

// Types whose implicitly called members have effects.
public sealed class Stamp { public override string ToString() => DateTime.UtcNow.Ticks.ToString(); }
public sealed class Probe : IDisposable { public void Dispose() => File.WriteAllText("/tmp/x", "x"); }
public sealed class Pair { public void Deconstruct(out int a, out int b) { a = DateTime.UtcNow.Second; b = 0; } }
public sealed class Eq : IEquatable<Eq>
{
    public bool Equals(Eq? other) => DateTime.UtcNow.Second == 1;
    public override bool Equals(object? obj) => Equals(obj as Eq);
    public override int GetHashCode() => 0;
}
public sealed record Holder(Eq Value);
public abstract record EqBase(Eq Value);
public sealed record Derived(int Id, Eq Value) : EqBase(Value);
public sealed record Ranked(int Id) : IComparable<Ranked> { public int CompareTo(Ranked? other) => DateTime.UtcNow.Second; }
public sealed record Copied(int Id) { Copied(Copied other) { Id = DateTime.UtcNow.Second; } }
public sealed class Counter(int n) { public int Next() => ++n; }
public sealed class Shelf { public int Count => DateTime.UtcNow.Second; public int this[int i] => i; }

public sealed class DomainError(string message) : Exception(message);
public sealed class PlainError : Exception { }
public sealed class LoggedError : Exception { public LoggedError() => Console.WriteLine("created"); }
public readonly record struct Level(int Value) : IComparable<Level>
{
    public int CompareTo(Level other) => DateTime.UtcNow.Second;
}
public sealed class Tariff
{
    static int created;
    readonly int[] shared = [0];
    Func<int>? later;
    int rate;
    public int Rate { get => rate; init => rate = value; }
    public string Code { get; init { field = value; rate = 7; } } = "";
    public int Counted { get => rate; init { rate = value; created++; } }
    public int Element { get => rate; init => shared[0] = value; }
    public int Deferred { get => rate; init => later = () => rate = value; }
    public Tariff? Other { get => null; init { if (value != null) value.rate = 1; } }
    public int Later() => later?.Invoke() ?? 0;
}

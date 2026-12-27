using System.Collections.Immutable;
using System.Globalization;
namespace Dp.Core;

// Ordinary procurement rules. Same inputs, same result, nothing else touched.
public static class Pure
{
    public static Money LineTotal(Line l) => new(l.Qty * l.Price.Amount);
    public static Method Choose(Money m) => m.Amount switch { <= 500_000m => Method.Specific, <= 5_000_000m => Method.Selective, _ => Method.EBidding };
    public static decimal Vat(decimal net) => decimal.Round(net * 0.07m, 2);
    public static decimal VatMath(decimal net) => Math.Round(net * 0.07m, 2);
    public static Money SumLinq(Request r) => new(r.Lines.Sum(l => l.Qty * l.Price.Amount));
    public static Money SumLoop(Request r) { var t = Money.Zero; foreach (var l in r.Lines) t += LineTotal(l); return t; }
    public static Bid? Lowest(ImmutableArray<Bid> bids) => bids.Where(b => !b.Vendor.Blacklisted).MinBy(b => b.Price.Amount);
    public static decimal Highest(ImmutableArray<Bid> bids) => bids.Max(b => b.Price.Amount);
    public static ImmutableArray<Bid> Ranking(ImmutableArray<Bid> bids) => [.. bids.OrderBy(b => b.Price.Amount).ThenBy(b => b.SubmittedAt)];
    public static ImmutableArray<Vendor> ByName(ImmutableArray<Vendor> v) => v.OrderBy(x => x.Name, StringComparer.Ordinal).ToImmutableArray();
    public static ImmutableDictionary<string, decimal> ByVendor(ImmutableArray<Bid> bids) =>
        bids.GroupBy(b => b.Vendor.TaxId).ToImmutableDictionary(g => g.Key, g => g.Sum(b => b.Price.Amount));
    public static int Query(ImmutableArray<Line> lines) => (from l in lines where l.Qty > 1 select l.Qty).Sum();
    public static Money SumMethodGroup(ImmutableArray<Line> lines) => new(lines.Sum(Amount));
    static decimal Amount(Line l) => LineTotal(l).Amount;
    public static Request AddLine(Request r, Line l) => r with { Lines = r.Lines.Add(l) };
    public static Request Rename(Request r, string note) => r with { Note = note };
    public static bool Overdue(Request r, DateOnly today) => r.DueDate is { } d && d < today;
    public static bool OverdueValue(Request r, DateOnly today) => r.DueDate.HasValue && r.DueDate.Value < today;
    public static DateTime Deadline(Request r) => r.CreatedAt.AddDays(7);
    public static bool ValidTaxId(string s) => s.Length == 13 && s.All(char.IsAsciiDigit);
    public static bool Blank(Request r) => string.IsNullOrWhiteSpace(r.Note);
    public static Result<Money> Approve(Money m) => m.Amount > 0 ? new Result<Money>.Ok(m) : new Result<Money>.Fail("amount");
    public static string Describe(Result<Money> r) => r switch { Result<Money>.Ok => "ok", Result<Money>.Fail f => f.Error, _ => "" };
    public static string DocNo(int year, int seq) => string.Create(CultureInfo.InvariantCulture, $"PR-{year}-{seq:D5}");
    public static string Label(int seq, Method m) => $"PR-{seq:D5} {m}";
    public static string Amounts(decimal d) => d.ToString("N2", CultureInfo.InvariantCulture);
    public static int? ParseQty(string s) => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out var q) ? q : null;
    public static bool SameVendor(Vendor a, Vendor b) => a == b;
    public static int Vendors(ImmutableArray<Bid> bids) => bids.Select(b => b.Vendor).Distinct().Count();
    public static decimal NetOf(decimal gross) { var (net, vat) = Split(gross); return net + 0 * vat; }
    static (decimal Net, decimal Vat) Split(decimal gross) => (gross / 1.07m, gross - gross / 1.07m);
    public static int Swap(int a, int b) { (a, b) = (b, a); return a - b; }
    public static int Span(Range r) { var (from, to) = r; return to - from; }
    public static int Unpack(Line l) { var (_, qty, _) = l; return qty; }
    public static bool Bulk(Line l) => l is (_, > 100, _);
    public static int Remainder(int a, int b) { Divide(a, b, out var rest); return rest; }
    static void Divide(int a, int b, out int rest) => rest = a % b;
    public static char CheckDigit(string s) => s[^1];
    public static int NamedQuery(ImmutableArray<Line> lines) { var bulk = lines.Where(l => l.Qty > 1); return bulk.Sum(l => l.Qty); }
    public static string Skus(ImmutableArray<Line> lines) => string.Join(", ", lines.Select(l => l.Sku));
    public static bool IsPrNumber(string s) => s.StartsWith("PR-", StringComparison.Ordinal);
    public static string Stamp(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    public static int ByKey(ImmutableArray<Bid> bids) => bids.GroupBy(b => new { b.Vendor.TaxId, b.SubmittedAt.Year }).Count();
    public static int ArrayLength(int[] xs) => xs.Length;
    public static int GridSize(int[,] grid) => grid.GetLength(0) * grid.GetLength(1);
    public static int ListCount(List<Line> lines) => lines.Count;
    public static int MapCount(Dictionary<string, Line> lines) => lines.Count;
    public static decimal GuardThrow(decimal net) => net >= 0 ? net : throw new ArgumentOutOfRangeException(nameof(net));
    public static int GuardHelpers(string sku, int qty)
    {
        ArgumentNullException.ThrowIfNull(sku);
        ArgumentException.ThrowIfNullOrWhiteSpace(sku);
        ArgumentOutOfRangeException.ThrowIfNegative(qty);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(qty, 1000);
        return qty;
    }
    public static string Exhaustive(Method m) => m switch
        { Method.Specific => "S", Method.Selective => "L", Method.EBidding => "E", _ => throw new System.Diagnostics.UnreachableException() };
    public static int DomainFailure(Line l) => l.Qty > 0 ? l.Qty : throw new DomainError("quantity " + l.Sku);
    public static int PlainFailure(int n) => n > 0 ? n : throw new PlainError();
    public static int Asserted(int n) { System.Diagnostics.Debug.Assert(n > 0); System.Diagnostics.Debug.Assert(n > 0, "positive"); return n; }
    public static int AssertedText(int n) { System.Diagnostics.Debug.Assert(n > 0, $"got {n}"); return n; }
    public static Tariff InitAccessors(int rate) => new() { Rate = rate, Code = "VAT" };
    public static int[] Installments(int total, int n) { var a = new int[n]; for (var i = 0; i < n; i++) a[i] = total / n; a[n - 1] += total % n; return a; }

    // Filling an object while it is being created
    public static Contract EntityFactory(int id) => Contract.Create(id, "draft");
    public static Contract EntityConstructor(int id) => new(id);
    public static Binder NewInsideNew(int id) => new(new Contract(id)) { Extra = new Contract(id + 1) };
}

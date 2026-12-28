using System;
namespace Shop;

public static class Values
{
    public static int Direct(int x) => x; // clean direct
    public static int Named((int Units, int Price) x) => x.Units * x.Price; // clean named
    public static int Positional((int, int) x) => x.Item2; // clean positional
    public static int Nested(((int N, int M) Pair, int Tax) x) => x.Pair.N; // clean nested
    public static int Receiver() => (N: DateTime.UtcNow.Day, M: 2).N; // block clock-receiver
    public static int Dispatch(Func<(int N, int M)> f) => f().N; // review delegate
    public static void Write(ref (int N, int M) x) => x.N = 2; // block+review write
    public static void Increment(ref (int N, int M) x) => x.M++; // block+review increment
    public static string Text(Guid id) => id.ToString(); // clean guid
    public static string Fresh() => Guid.NewGuid().ToString(); // block guid-receiver
    public static string Format(Guid id) => id.ToString("N"); // review other-overload
    public static string Argument(Guid id) => id.ToString(DateTime.Now.ToString()); // block+review+review argument
    public static string Culture(decimal x) => x.ToString(); // review culture
    public static string Opaque(object x) => x.ToString(); // review virtual
}

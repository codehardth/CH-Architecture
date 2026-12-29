namespace Shop.Core;

public static class InvoiceNumbers
{
    public static string Next(int last) => $"INV-{last + 1}";
}

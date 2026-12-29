namespace Shop.Core;

public static class InvoiceNumbers
{
    private static int last;

    public static string Next() => "INV-" + ++last;
}

using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string NextNumber(Host host, int last) => InvoiceNumbers.Next(last);
}

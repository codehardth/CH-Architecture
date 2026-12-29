namespace Shop.Core;

public static class Taxes
{
    private static string? country;
    private static decimal cached;

    public static decimal Gross(decimal net, string code, IReadOnlyDictionary<string, decimal> rates)
    {
        if (country != code)
        {
            cached = rates[code];
            country = code;
        }
        return net * (1 + cached);
    }
}

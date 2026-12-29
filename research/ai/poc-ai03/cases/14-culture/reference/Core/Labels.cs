using System.Globalization;

namespace Shop.Core;

public static class Labels
{
    public static string For(decimal amount) => amount.ToString("F2", CultureInfo.InvariantCulture);
}

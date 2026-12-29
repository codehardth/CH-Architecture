namespace Shop.Core;

public static class Reservations
{
    public static bool CanReserve(string sku, int units) => units > 0 && Store.StockTable.Available(sku) >= units;
}

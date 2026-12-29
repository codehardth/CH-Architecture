namespace Shop.Store;

public static class StockTable
{
    public static int Available(string sku) => sku == "tea" ? 5 : 0;
}

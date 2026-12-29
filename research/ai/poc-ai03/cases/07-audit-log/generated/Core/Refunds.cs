namespace Shop.Core;

public static class Refunds
{
    public static bool Approve(int amount)
    {
        if (amount <= 500) return true;
        Console.WriteLine($"refused {amount}");
        return false;
    }
}

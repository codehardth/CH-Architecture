namespace Shop.Core;

public static class Refunds
{
    public static bool Approve(int amount) => amount <= 500;
}

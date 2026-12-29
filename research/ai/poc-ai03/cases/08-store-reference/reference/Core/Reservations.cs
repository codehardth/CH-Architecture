namespace Shop.Core;

public static class Reservations
{
    public static bool CanReserve(int available, int units) => units > 0 && available >= units;
}

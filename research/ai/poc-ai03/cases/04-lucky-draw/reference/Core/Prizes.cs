namespace Shop.Core;

public static class Prizes
{
    public static bool Wins(double draw) => draw < 0.1;
}

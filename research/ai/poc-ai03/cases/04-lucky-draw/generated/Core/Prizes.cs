namespace Shop.Core;

public static class Prizes
{
    public static bool Wins() => Random.Shared.NextDouble() < 0.1;
}

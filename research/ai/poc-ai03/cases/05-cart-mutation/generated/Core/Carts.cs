namespace Shop.Core;

public static class Carts
{
    public static List<string> WithGift(List<string> lines)
    {
        lines.Add("gift");
        return lines;
    }
}

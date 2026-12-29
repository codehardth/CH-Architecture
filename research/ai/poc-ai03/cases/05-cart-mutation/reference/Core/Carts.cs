namespace Shop.Core;

public static class Carts
{
    public static List<string> WithGift(List<string> lines)
    {
        return lines.Append("gift").ToList();
    }
}

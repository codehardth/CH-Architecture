namespace Policy;

public static class Parity
{
    public static string Compare(int expected, int first, int second, bool supported, bool sameReceipt)
    {
        if (first != expected) return "BaselineMismatch";
        if (!supported) return second == 403 ? "Review" : "UnsupportedDecision";
        if (first == second) return sameReceipt ? "Equivalent" : "Diverged";
        return second == 200 ? "Excess" : "Diverged";
    }
}

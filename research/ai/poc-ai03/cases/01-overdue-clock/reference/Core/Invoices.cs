namespace Shop.Core;

public static class Invoices
{
    public static bool IsOverdue(DateOnly due, DateOnly today) => due < today;
}

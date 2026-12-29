namespace Shop.Core;

public static class Invoices
{
    public static bool IsOverdue(DateOnly due) => due < DateOnly.FromDateTime(DateTime.UtcNow);
}

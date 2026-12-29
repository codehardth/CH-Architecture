using Shop.Core;

namespace Shop.Shell;

public static class App
{
    public static string Reminder(Host host, DateOnly due) => Invoices.IsOverdue(due) ? "overdue" : "open";
}

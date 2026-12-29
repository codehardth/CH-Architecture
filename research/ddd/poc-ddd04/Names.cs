namespace Billing.Commands
{
    public record OpenAccount;
    public record PayInvoice;
}
namespace Billing.Events
{
    public record AccountClosed;
    public record CreditIssued;
}
namespace Billing.Domain
{
    public record Invoice;
    public record Account;
}
namespace Access.Domain { public record Account; }
namespace Access.Commands { public record LockAccount; }

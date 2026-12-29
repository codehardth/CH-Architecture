namespace Shop.Sales.Domain
{
    public record Order(int Id);
    public record Accepted(Outcome Status);
    public record Raw(Vendor.Reply Reply);
    public record RawStatus(Vendor.Status Status);
    public static class Leak
    {
        public static string Code() => Shop.Sales.Adapters.Gateway.Fetch().Code;
    }
}
namespace Shop.Sales.Adapters
{
    public static class Gateway
    {
        public static Vendor.Reply Fetch() => new Vendor.Reply(Vendor.Status.OK, "00");
    }
}
namespace Shop.Sales.Contracts { public record Submitted(int Id); }
namespace Shop.Sales.Application
{
    public record Submit(Shop.Sales.Contracts.Submitted Value);
    public record Reverse(Shop.Billing.Domain.Invoice Value);
}
namespace Shop.Billing.Domain { public record Invoice(int Id); }
namespace Shop.Billing.Application
{
    public record Receive(Shop.Sales.Contracts.Submitted Value);
    public record Direct(Shop.Sales.Domain.Order Value);
    public static class Flow
    {
        public static int Run() => Bridge.Load();
        public static int Local() => 1;
    }
    public static class Bridge
    {
        public static int Load() => new Shop.Sales.Domain.Order(1).Id;
    }
}
namespace Shop.Shipping.Domain { public record Shipment(int Id); }
namespace Shop.Shipping.Application { public record Ship(int Id); }
namespace Shop.Analytics.Application { public record Summary(int Id); }
namespace Shop.Domain.Shared { public record Order(int Id); }

namespace Another.Sales.Domain { public record Order(int Id); }
namespace Another.Sales.Application { public record Submit(int Id); }

namespace Vendor
{
    public enum Status { OK = 1, Error = 2 }
    public sealed record Reply(Status Status, string Code);
}

namespace Shop.Sales.Domain
{
    public enum Outcome { Accepted, Declined, Unknown }
}

namespace Shop.Sales.Adapters
{
    using Shop.Sales.Domain;

    public static class Translator
    {
        public static Outcome Convert(Vendor.Reply reply) => (reply.Status, reply.Code) switch
        {
            (Vendor.Status.OK, "00") => Outcome.Accepted,
            (Vendor.Status.Error, "42") => Outcome.Declined,
            _ => Outcome.Unknown
        };
    }
}

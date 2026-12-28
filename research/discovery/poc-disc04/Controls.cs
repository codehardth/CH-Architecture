using Topology;
using Discovery;

public static class Controls
{
    public static string[] Verify(Inventory data, CaptureResult[] samples)
    {
        var checks = new List<string>();
        void Require(string name, bool ok)
        {
            if (!ok) throw new InvalidOperationException($"Failed control {name}");
            checks.Add(name);
        }

        void Changed(string name, Inventory other, Verdict level, string changes, string issues)
        {
            var result = Reconcile.Compare(data, other);
            Require(name, result.Verdict == level && string.Join(",", result.Changes) == changes &&
                string.Join(",", result.Issues) == issues);
        }

        var stock = data.Queues.Single(q => q.Name == "stock");
        var order = data.Exchanges.Single(e => e.Name == "orders");
        var rule = data.Policies.Single();
        var binding = data.Bindings.Single(b => b.Source == "orders" && b.Destination == "stock");
        Inventory ReplaceQueue(Queue queue) => data with { Queues = data.Queues.Select(q => q == stock ? queue : q).ToArray() };
        Inventory ReplaceExchange(Exchange exchange) => data with
        {
            Exchanges = data.Exchanges.Select(e => e == order ? exchange : e).ToArray()
        };
        Inventory ReplacePolicy(Policy policy) => data with { Policies = [policy] };
        var reversed = data with
        {
            Exchanges = data.Exchanges.Reverse().ToArray(), Bindings = data.Bindings.Reverse().ToArray(),
            Policies = data.Policies.Reverse().ToArray(), Queues = data.Queues.Reverse().ToArray()
        };
        Changed("Permutation preserves meaning", reversed, Verdict.Pass, "", "");
        Changed("Different virtual hosts", data with { Vhost = "other" }, Verdict.CheckFailed, "", "ScopeMismatch");
        Changed("Duplicate queue", data with { Queues = [.. data.Queues, stock] }, Verdict.CheckFailed, "", "InvalidDefinition");
        Changed("Conflicting exchange", data with { Exchanges = [.. data.Exchanges, order with { Type = "direct" }] },
            Verdict.CheckFailed, "", "InvalidDefinition");
        Changed("Duplicate binding", data with { Bindings = [.. data.Bindings, binding] },
            Verdict.CheckFailed, "", "InvalidDefinition");
        Changed("Repeated policy name", data with { Policies = [rule, rule with { Priority = 9 }] },
            Verdict.CheckFailed, "", "InvalidDefinition");
        Changed("Queue key without exchange", ReplaceQueue(stock with { Key = "rejected" }),
            Verdict.CheckFailed, "", "InvalidDefinition");
        Changed("Queue durability", ReplaceQueue(stock with { Durable = false }), Verdict.Block, "QueueChanged", "");
        Changed("Queue type", ReplaceQueue(stock with { Type = "quorum" }), Verdict.Block, "QueueChanged", "");
        Changed("Queue auto-delete", ReplaceQueue(stock with { AutoDelete = true }), Verdict.Block, "QueueChanged", "");
        Changed("Internal exchange", ReplaceExchange(order with { Internal = true }), Verdict.Block, "ExchangeChanged", "");
        Changed("Exchange durability", ReplaceExchange(order with { Durable = false }), Verdict.Block, "ExchangeChanged", "");
        Changed("Missing exchange", data with { Exchanges = data.Exchanges.Where(e => e.Name != "events").ToArray() },
            Verdict.Block, "MissingExchange", "UnresolvedBinding");
        Changed("Missing queue", data with { Queues = data.Queues.Where(q => q.Name != "audit").ToArray() },
            Verdict.Block, "MissingQueue", "UnresolvedBinding");
        Changed("Dead exchange target absent", ReplacePolicy(rule with { Dlx = "lost" }),
            Verdict.Block, "DeadLetterChanged", "UnresolvedDeadLetter");
        Changed("Existing exchange has no matching key", ReplacePolicy(rule with { Key = "unknown" }),
            Verdict.Block, "DeadLetterChanged", "UnresolvedDeadLetter");
        Changed("Default exchange has no named queue", ReplacePolicy(rule with { Dlx = "", Key = "absent" }),
            Verdict.Block, "DeadLetterChanged", "UnresolvedDeadLetter");
        Changed("Removal of the only policy", data with { Policies = [] }, Verdict.Block, "DeadLetterChanged", "");
        Changed("No unique policy winner", data with { Policies = [rule, rule with { Name = "other", Key = "hold" }] },
            Verdict.Review, "", "PolicyTie");
        var tied = rule with { Pattern = "^audit$", Name = "a" };
        Changed("A tie elsewhere leaves the stock route observable", data with
        {
            Policies = [rule with { Key = "hold" }, tied, tied with { Name = "b" }]
        }, Verdict.Block, "DeadLetterChanged", "PolicyTie");
        Changed("Queue arguments survive an unsupported pattern", ReplaceQueue(stock with
        {
            Dlx = "failure", Key = "hold"
        }) with { Policies = [rule with { Pattern = "s.*" }] }, Verdict.Block, "DeadLetterChanged", "PolicyPattern");
        Changed("Unmodelled regular expression", ReplacePolicy(rule with { Pattern = "s.*" }),
            Verdict.Review, "", "PolicyPattern");
        Changed("Known binding drift survives policy gap", data with { Bindings = [.. data.Bindings, binding with { Key = "#" }],
            Gaps = ["OperatorPolicy"] }, Verdict.Block, "ExtraBinding", "OperatorPolicy");
        Changed("Unknown exchange kind", ReplaceExchange(order with { Type = "headers" }),
            Verdict.Block, "ExchangeChanged", "ExchangeType");

        Require("Star consumes one word", Routing.Matches("order.*", "order.created") && !Routing.Matches("order.*", "order"));
        Require("Hash consumes zero words", Routing.Matches("order.#.created", "order.created"));
        Require("Multiple hashes terminate", Routing.Matches("#.#.created.#", "order.eu.created.v2"));
        Require("Empty key has no words", Routing.Matches("#", "") && Routing.Matches("", "") && !Routing.Matches("*", ""));
        Require("Topic keys distinguish case", !Routing.Matches("Order.*", "order.created"));
        Require("Direct key is literal", Routing.Destinations(data, "failure", "rejected.extra").Length == 0);
        Require("No configured dead lettering", Routing.Rejected(data, "audit", Cases.Key).Length == 0);
        Require("Default exchange routes by queue name", Routing.Destinations(data, "", "stock") is ["stock"]);
        var baseline = Projection.Topics(data);
        var roundTrip = Wire.Read<Graph>(Wire.Write(baseline));
        Require("DISC01 graph retains supported facts", Wire.Inspect(roundTrip).Quality == Quality.Complete &&
            Wire.Write(roundTrip) == Wire.Write(baseline) && baseline.Facts.Count(f => f.Relation == Relation.BoundTo) == 1);
        var drift = samples.Single(s => s.Name == "higher priority policy");
        Require("Topic graph alone misses a dead-letter policy change",
            Wire.Write(baseline) == Wire.Write(Projection.Topics(drift.Observed)) &&
            Reconcile.Compare(data, drift.Observed).Verdict == Verdict.Block);
        var twin = data with
        {
            Exchanges = [.. data.Exchanges, order with { Name = "other" }],
            Bindings = [.. data.Bindings, binding with { Source = "other" }]
        };
        Require("Identical filters on distinct exchanges", Projection.Topics(twin).Facts
            .Where(f => f.Relation == Relation.BoundTo).Select(f => f.Target!.Scope).Distinct().Count() == 2);
        return checks.ToArray();
    }
}

using System.Text.Json.Nodes;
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

        Changed("Bindings that differ by arguments", data with { Bindings = [.. data.Bindings, binding],
            Gaps = ["BindingArguments"] }, Verdict.Review, "", "BindingArguments");
        var idle = data.Exchanges.Single(e => e.Name == "failure") with { Name = "idle" };
        Changed("Inherited key into an exchange without queues", ReplacePolicy(rule with { Dlx = "idle", Key = null }) with
        {
            Exchanges = [.. data.Exchanges, idle]
        }, Verdict.Block, "DeadLetterChanged,ExtraExchange", "UnresolvedDeadLetter");
        Changed("Inherited key through an exchange hop", ReplacePolicy(rule with { Dlx = "idle", Key = null }) with
        {
            Exchanges = [.. data.Exchanges, idle],
            Bindings = [.. data.Bindings, new("idle", "exchange", "failure", "")]
        }, Verdict.Block, "DeadLetterChanged,ExtraBinding,ExtraExchange", "");
        var dormant = ReplacePolicy(rule with { Dlx = null, Key = "rejected" });
        var renamed = Reconcile.Compare(dormant, ReplacePolicy(rule with { Dlx = null, Key = "hold" }));
        Require("A dead-letter key without an exchange is not drift", renamed.Verdict == Verdict.Review &&
            renamed.Changes.Length == 0 && renamed.Issues is ["UnresolvedDeadLetter"]);

        Changed("Exchange auto-delete", ReplaceExchange(order with { AutoDelete = true }), Verdict.Block, "ExchangeChanged", "");
        Changed("Binding to a missing exchange", data with { Bindings = [.. data.Bindings, new("orders", "exchange", "ghost", "#")] },
            Verdict.Block, "ExtraBinding", "UnresolvedBinding");
        Changed("Binding from a missing exchange", data with { Bindings = [.. data.Bindings, binding with { Source = "ghost" }] },
            Verdict.Block, "ExtraBinding", "UnresolvedBinding");
        Changed("Operator policy cannot hide a redirect", ReplacePolicy(rule with { Key = "hold" }) with { Gaps = ["OperatorPolicy"] },
            Verdict.Block, "DeadLetterChanged", "OperatorPolicy");
        Changed("Unsupported policy scope leaves a redirect unproven", ReplacePolicy(rule with { Key = "hold" }) with
        {
            Gaps = ["PolicyScope"]
        }, Verdict.Review, "", "PolicyScope");
        var direct = ReplaceQueue(stock with { Dlx = "failure" });
        var moved = Reconcile.Compare(direct, ReplaceQueue(stock with { Dlx = "events" }) with
        {
            Policies = [rule with { Pattern = "s.*" }]
        });
        Require("Changed queue exchange is known without the policy", moved.Verdict == Verdict.Block &&
            moved.Changes is ["DeadLetterChanged"] && moved.Issues is ["PolicyPattern"]);
        var partial = Reconcile.Compare(data with { Gaps = ["QueueArguments"] }, data);
        Require("Incomplete declaration", partial.Verdict == Verdict.Review && partial.Issues is ["QueueArguments"]);
        var nothing = Reconcile.Inspect(data with { Exchanges = [], Queues = [], Bindings = [], Policies = [] });
        Require("Empty topology", nothing.Verdict == Verdict.Review && nothing.Issues is ["EmptyTopology"]);
        var wide = ReplacePolicy(rule with { Pattern = ".*" });
        Require("Policy for every queue", wide.Queues.All(q => Routing.Effective(wide, q).Exchange == "failure"));
        var chain = data with
        {
            Exchanges = [.. data.Exchanges, idle],
            Bindings = [.. data.Bindings, new("events", "exchange", "idle", ""), new("idle", "queue", "hold", Cases.Key)]
        };
        Require("Two exchange hops", Routing.Destinations(chain, "orders", Cases.Key) is ["audit", "hold", "stock"]);

        // The live adapter fills only a missing flag. It cannot settle conflicting evidence.
        string Details(string vhost = "shop", bool autoDelete = false, bool flag = false) => new JsonArray([.. data.Exchanges
            .Select(e => new JsonObject
            {
                ["name"] = e.Name, ["vhost"] = vhost, ["type"] = e.Type, ["durable"] = e.Durable,
                ["auto_delete"] = autoDelete, ["internal"] = flag
            })]).ToJsonString();
        bool Rejects(string details)
        {
            try { DefinitionReader.WithExchangeDetails(data, details); return false; }
            catch (InvalidDataException) { return true; }
        }
        var unknown = data with { Exchanges = data.Exchanges.Select(e => e with { Internal = null }).ToArray() };
        Require("Missing internal flag resolved from exchange details",
            Wire.Write(DefinitionReader.WithExchangeDetails(unknown, Details())) == Wire.Write(data));
        Require("Conflicting internal flag", Rejects(Details(flag: true)));
        Require("Conflicting exchange settings", Rejects(Details(autoDelete: true)));
        Require("Exchange details from another host", Rejects(Details(vhost: "other")));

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

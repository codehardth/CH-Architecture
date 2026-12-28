using System.Text.Json.Nodes;

public sealed record Trial(string Name, string Changes = "", string Normal = "audit,stock",
    string Rejected = "dead", string Dlx = "failure", string DeadKey = "rejected");

public static class Cases
{
    public const string Key = "order.created";
    public const string Fixture = "fixtures/declared.json";
    public static readonly Trial[] All = [
        new("baseline"),
        new("higher priority policy", "DeadLetterChanged", Rejected: "hold", DeadKey: "hold"),
        new("lower priority policy"),
        new("argument masks policy change"),
        new("exchange argument with policy key"),
        new("argument redirects rejection", "DeadLetterChanged", Rejected: "hold", DeadKey: "hold"),
        new("original key retained", "DeadLetterChanged", Rejected: "hold", DeadKey: Key),
        new("empty key explicit", "DeadLetterChanged", Rejected: "hold", DeadKey: ""),
        new("default exchange", "DeadLetterChanged", Rejected: "hold", Dlx: "", DeadKey: "hold"),
        new("dead-letter fanout", "ExchangeChanged", Rejected: "dead,hold"),
        new("extra receiver", "ExtraBinding", Normal: "audit,hold,stock"),
        new("overlap to one queue", "ExtraBinding"),
        new("remove exchange hop", "MissingBinding", Normal: "stock"),
        new("replace topic filter", "ExtraBinding,MissingBinding"),
        new("return exchange hop", "ExtraBinding"),
        new("reroute rejected key", "ExtraBinding,MissingBinding", Rejected: "hold"),
        new("same names across kinds", "ExtraBinding,ExtraExchange,ExtraQueue", Normal: "audit,events,stock"),
        new("argument exchange over policy", "DeadLetterChanged", Rejected: "audit", Dlx: "events")
    ];

    // Mutate a broker-native declaration, separately from the assertions above.
    public static JsonObject Install(Trial trial)
    {
        var root = JsonNode.Parse(File.ReadAllText(Fixture))!.AsObject();
        var exchanges = root["exchanges"]!.AsArray();
        var queues = root["queues"]!.AsArray();
        var bindings = root["bindings"]!.AsArray();
        var policies = root["policies"]!.AsArray();
        var definition = policies[0]!["definition"]!.AsObject();
        var args = queues[0]!["arguments"]!.AsObject();
        void Add(string source, string kind, string destination, string key) => bindings.Add(new JsonObject
        {
            ["source"] = source, ["destination_type"] = kind, ["destination"] = destination,
            ["routing_key"] = key, ["arguments"] = new JsonObject()
        });
        switch (trial.Name)
        {
            case "baseline": break;
            case "higher priority policy":
            case "lower priority policy":
                var other = policies[0]!.DeepClone();
                other["name"] = "divert";
                other["priority"] = trial.Name == "higher priority policy" ? 2 : 0;
                other["definition"]!["dead-letter-routing-key"] = "hold";
                policies.Add(other);
                break;
            case "argument masks policy change":
                args["x-dead-letter-exchange"] = "failure";
                args["x-dead-letter-routing-key"] = "rejected";
                definition["dead-letter-routing-key"] = "hold";
                break;
            case "exchange argument with policy key": args["x-dead-letter-exchange"] = "failure"; break;
            case "argument redirects rejection":
                args["x-dead-letter-exchange"] = "failure";
                args["x-dead-letter-routing-key"] = "hold";
                break;
            case "original key retained": definition.Remove("dead-letter-routing-key"); break;
            case "empty key explicit": definition["dead-letter-routing-key"] = ""; break;
            case "default exchange":
                definition["dead-letter-exchange"] = "";
                definition["dead-letter-routing-key"] = "hold";
                break;
            case "dead-letter fanout": exchanges[2]!["type"] = "fanout"; break;
            case "extra receiver": Add("orders", "queue", "hold", "order.#"); break;
            case "overlap to one queue": Add("orders", "queue", "stock", "order.#"); break;
            case "remove exchange hop": bindings.RemoveAt(1); break;
            case "replace topic filter": bindings[0]!["routing_key"] = "order.#"; break;
            case "return exchange hop": Add("events", "exchange", "orders", ""); break;
            case "reroute rejected key": bindings[3]!["destination"] = "hold"; break;
            case "same names across kinds":
                var queue = queues[0]!.DeepClone();
                queue["name"] = "events";
                queues.Add(queue);
                var exchange = exchanges[1]!.DeepClone();
                exchange["name"] = "stock";
                exchanges.Add(exchange);
                Add("orders", "queue", "events", "order.#");
                break;
            case "argument exchange over policy": args["x-dead-letter-exchange"] = "events"; break;
            default: throw new InvalidOperationException(trial.Name);
        }
        return root;
    }
}

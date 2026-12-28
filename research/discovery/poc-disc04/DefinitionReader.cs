using System.Text.Json;
using Topology;

// RabbitMQ's single-vhost definitions export. Only the topology allowlist survives.
public static class DefinitionReader
{
    public static Inventory Read(string text)
    {
        using var doc = JsonDocument.Parse(text, new JsonDocumentOptions { AllowDuplicateProperties = false, MaxDepth = 32 });
        var root = doc.RootElement;
        if (Value(root, "rabbitmq_definition_format") != "single_virtual_host" || root.TryGetProperty("vhosts", out _))
            throw new InvalidDataException("WrongFormat");
        var scope = Value(root, "original_vhost_name");
        var gaps = new HashSet<string>();
        var fallback = Optional(root, "default_queue_type");
        JsonElement[] Items(string name)
        {
            var items = root.GetProperty(name).EnumerateArray().ToArray();
            foreach (var item in items)
                if (item.TryGetProperty("vhost", out _) && Value(item, "vhost") != scope)
                    throw new InvalidDataException("MixedScope");
            return items;
        }
        // RabbitMQ exports operator policies, shovels and federation as runtime parameters.
        // Virtual host limits restrict new resources and connections. They do not route messages.
        foreach (var parameter in Items("parameters"))
        {
            var component = Value(parameter, "component");
            if (component != "vhost-limits")
                gaps.Add(component == "operator_policy" ? "OperatorPolicy" : "RuntimeParameter");
        }
        void Other(JsonElement args, string gap, params string[] allowed)
        {
            if (args.EnumerateObject().Any(p => !allowed.Contains(p.Name))) gaps.Add(gap);
        }

        var exchanges = Items("exchanges").Select(e =>
        {
            Other(e.GetProperty("arguments"), "ExchangeArguments");
            return new Exchange(Value(e, "name"), Value(e, "type"), Flag(e, "durable"),
                Flag(e, "auto_delete"), e.TryGetProperty("internal", out _) ? Flag(e, "internal") : null);
        }).ToArray();
        var queues = Items("queues").Select(q =>
        {
            var a = q.GetProperty("arguments");
            Other(a, "QueueArguments", "x-queue-type", "x-dead-letter-exchange", "x-dead-letter-routing-key");
            var type = Optional(a, "x-queue-type");
            var explicitType = Optional(q, "type");
            if (type != null && explicitType != null && type != explicitType) throw new InvalidDataException("QueueType");
            if (q.TryGetProperty("exclusive", out _) && Flag(q, "exclusive")) gaps.Add("ExclusiveQueue");
            return new Queue(Value(q, "name"), type ?? explicitType ?? fallback,
                Flag(q, "durable"), Flag(q, "auto_delete"), Optional(a, "x-dead-letter-exchange"),
                Optional(a, "x-dead-letter-routing-key"));
        }).ToArray();
        var bindings = Items("bindings").Select(b =>
        {
            Other(b.GetProperty("arguments"), "BindingArguments");
            var kind = Value(b, "destination_type");
            if (kind is not ("queue" or "exchange")) throw new InvalidDataException("DestinationType");
            return new Binding(Value(b, "source"), kind, Value(b, "destination"), Value(b, "routing_key", true));
        }).ToArray();
        var policies = Items("policies").Select(p =>
        {
            if (Value(p, "apply-to") != "queues") gaps.Add("PolicyScope");
            var d = p.GetProperty("definition");
            Other(d, "PolicyDefinition", "dead-letter-exchange", "dead-letter-routing-key");
            return new Policy(Value(p, "name"), Value(p, "pattern", true), p.GetProperty("priority").GetInt32(),
                Optional(d, "dead-letter-exchange"), Optional(d, "dead-letter-routing-key"));
        }).ToArray();
        return new(scope, Sort(exchanges), Sort(queues), Sort(bindings), Sort(policies), gaps.Order(StringComparer.Ordinal).ToArray());
    }

    // Some exports omit the internal flag. Resolve it from the management inventory,
    // matching both host and exchange identity. Never infer false from a missing flag.
    public static Inventory WithExchangeDetails(Inventory data, string details)
    {
        using var doc = JsonDocument.Parse(details, new JsonDocumentOptions { AllowDuplicateProperties = false });
        var items = doc.RootElement.EnumerateArray().ToArray();
        if (items.Any(e => Value(e, "vhost") != data.Vhost)) throw new InvalidDataException("MixedScope");
        var exchanges = data.Exchanges.Select(e =>
        {
            var item = items.Single(x => Value(x, "name", true) == e.Name);
            var internalFlag = Flag(item, "internal");
            if (Value(item, "type") != e.Type || Flag(item, "durable") != e.Durable ||
                Flag(item, "auto_delete") != e.AutoDelete || e.Internal != null && e.Internal != internalFlag)
                throw new InvalidDataException("ConflictingExchange");
            return e with { Internal = internalFlag };
        }).ToArray();
        return data with { Exchanges = Sort(exchanges) };
    }

    private static T[] Sort<T>(T[] rows) => rows.OrderBy(x => Wire.Write(x), StringComparer.Ordinal).ToArray();
    private static bool Flag(JsonElement row, string property) => row.GetProperty(property).GetBoolean();
    private static string? Optional(JsonElement row, string property) =>
        row.TryGetProperty(property, out _) ? Value(row, property, true) : null;
    private static string Value(JsonElement row, string property, bool allowEmpty = false)
    {
        var value = row.GetProperty(property).GetString();
        if (value == null || !allowEmpty && string.IsNullOrWhiteSpace(value) || value.Any(char.IsControl))
            throw new InvalidDataException("InvalidValue");
        return value;
    }
}

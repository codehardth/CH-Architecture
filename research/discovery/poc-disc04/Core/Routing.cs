namespace Topology;

public static class Routing
{
    // A finite set of reachable word positions avoids exponential backtracking on repeated hashes.
    public static bool Matches(string pattern, string key)
    {
        var words = key.Length == 0 ? new string[0] : key.Split('.');
        var tokens = pattern.Length == 0 ? new string[0] : pattern.Split('.');
        int[] positions = [0];
        foreach (var token in tokens)
        {
            if (positions.Length == 0) return false;
            positions = token == "#"
                ? Enumerable.Range(positions[0], words.Length - positions[0] + 1).ToArray()
                : positions.Where(i => i < words.Length && (token == "*" || words[i] == token))
                    .Select(i => i + 1).ToArray();
        }
        return positions.Any(i => i == words.Length);
    }

    private static bool Accepts(Inventory data, Binding b, string key) =>
        data.Exchanges.Any(e => e.Name == b.Source && e.Type switch
        {
            "direct" => b.Key == key,
            "topic" => Matches(b.Key, key),
            "fanout" => true,
            _ => false
        });

    // Only expand a validated, complete inventory. A queue reached twice is one destination.
    public static string[] Destinations(Inventory data, string source, string key) => source == ""
        ? data.Queues.Any(q => q.Name == key) ? [key] : []
        : Queues(data.Bindings.Where(b => Accepts(data, b, key)).ToArray(), source);

    // With an inherited key, any binding may match. No queue behind the exchange means every rejection is lost.
    public static bool ReachesQueue(Inventory data, string source) => Queues(data.Bindings, source).Length > 0;

    private static string[] Queues(Binding[] matches, string source)
    {
        string[] reached = [source];
        while (true)
        {
            var next = reached.Concat(matches.Where(b => b.DestinationType == "exchange" &&
                reached.Any(name => name == b.Source)).Select(b => b.Destination)).Distinct().ToArray();
            if (next.Length == reached.Length) break;
            reached = next;
        }
        return matches.Where(b => b.DestinationType == "queue" && reached.Any(name => name == b.Source))
            .Select(b => b.Destination).Distinct().Order(StringComparer.Ordinal).ToArray();
    }

    public static bool Supported(string pattern) => pattern == ".*" ||
        (pattern.Length > 2 && pattern[0] == '^' && pattern[^1] == '$' &&
            Enumerable.Range(1, pattern.Length - 2).All(i =>
                char.IsAsciiLetterOrDigit(pattern[i]) || pattern[i] is '-' or '_'));

    public static Policy[] Winners(Inventory data, Queue queue)
    {
        var applicable = data.Policies.Where(p => p.Pattern == ".*" || p.Pattern == "^" + queue.Name + "$").ToArray();
        return applicable.Where(p => !applicable.Any(other => other.Priority > p.Priority)).ToArray();
    }

    public static DeadLetter Effective(Inventory data, Queue queue)
    {
        var policy = Winners(data, queue).SingleOrDefault();
        return new(queue.Name, policy?.Name, queue.Dlx ?? policy?.Dlx, queue.Key ?? policy?.Key);
    }

    public static string[] Rejected(Inventory data, string queue, string originalKey)
    {
        var route = Effective(data, data.Queues.Single(q => q.Name == queue));
        return route.Exchange == null ? [] : Destinations(data, route.Exchange, route.Key ?? originalKey);
    }
}

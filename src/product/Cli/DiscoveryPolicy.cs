using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Architecture.Discovery;
using Architecture.Reader;

namespace ChArch;

internal sealed record Proposal(string Before, string After, string Diff, string Approval, bool Applied);

internal static class DiscoveryPolicy
{
    private const string Identifier = "[A-Za-z_][A-Za-z_0-9]*";
    private static readonly Regex Qualified = new(@"\A" + Identifier + @"(?:\." + Identifier + @")+(?:<,*>)?\z",
        RegexOptions.NonBacktracking);

    internal static Marker[] Markers(Node root)
    {
        if (!root.Has("ddd")) return [];
        var settings = root["ddd"].Map("aggregateRoots")["aggregateRoots"].Map("", "interfaces", "baseClasses");
        var markers = new List<Marker>();
        var seen = new HashSet<(string, string, string?)>();
        foreach (var kind in new[] { "interfaces", "baseClasses" })
        {
            if (!settings.Has(kind)) continue;
            foreach (var item in settings[kind].Sequence())
            {
                string? assembly = null;
                var name = item;
                if (item.IsMapping)
                {
                    name = item.Map("type assembly")["type"];
                    assembly = item["assembly"].Text();
                    if (!Regex.IsMatch(assembly, @"\A[A-Za-z0-9_][A-Za-z0-9_.-]*\z"))
                        throw item.Error("SPEC004", "Expected a simple assembly name");
                }
                var type = name.Text();
                if (!Qualified.IsMatch(type)) throw name.Error("SPEC004", "Use a qualified marker such as Shop.Root<>");
                if (!seen.Add((kind, type, assembly))) throw item.Error("SPEC006", "Duplicate aggregate root marker");
                markers.Add(new(kind, type, assembly, (int)name.At.Line));
            }
        }
        return [.. markers];
    }

    // Edit only the relevant tokens. Preserve comments, flow style, BOM, line endings and other policy sections.
    internal static Proposal Preview(string path, byte[] bytes, Node root, Policy policy, string[] selected,
        Inventory evidence, string? approve)
    {
        var before = Encoding.UTF8.GetString(bytes);
        var offset = before.Length - before.TrimStart('\uFEFF').Length;
        var newline = before.Contains("\r\n") ? "\r\n" : "\n";
        var list = string.Join(", ", selected.Select(Configuration.Quote));
        int Start(Node node) => checked((int)node.At.Index + offset);
        static string Indent(Node node) => new(' ', checked((int)node.At.Column - 1));
        string after;
        if (!root.Has("purity"))
        {
            var block = root.Flow ? $"purity: {{profile: pragmatic, entities: [{list}]}}, "
                : $"purity:{newline}{Indent(root)}  profile: pragmatic{newline}{Indent(root)}  entities: [{list}]{newline}{Indent(root)}";
            after = before.Insert(Start(root) + (root.Flow ? 1 : 0), block);
        }
        else if (!root["purity"].Has("entities"))
        {
            var purity = root["purity"];
            var profile = purity["profile"];
            var length = checked((int)(profile.End.Index - profile.At.Index));
            var addition = $"entities: [{list}]" + (purity.Flow ? ", " : newline + Indent(purity));
            after = before.Remove(Start(profile), length).Insert(Start(profile), "pragmatic")
                .Insert(Start(purity) + (purity.Flow ? 1 : 0), addition);
        }
        else
        {
            var entries = root["purity"]["entities"];
            var addition = entries.Flow ? list + ", " :
                string.Concat(selected.Select(t => "- " + Configuration.Quote(t) + newline + Indent(entries)));
            after = before.Insert(Start(entries) + (entries.Flow ? 1 : 0), addition);
        }
        var updated = Encoding.UTF8.GetBytes(after);
        var parsed = Configuration.Core(Node.Parse(after.TrimStart('\uFEFF')), path);
        if (updated.Length > 65536 || parsed.Project != policy.Project ||
            !parsed.ReviewEntities.Select(e => e.Name).SequenceEqual(selected.Concat(policy.ReviewEntities.Select(e => e.Name))))
            throw new Problem("DISC003", "Cannot safely extend this policy.");
        var approval = Convert.ToHexStringLower(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(
            new { Configuration.Version, path, before, after, evidence })));
        var diff = Diff(before, after);
        if (approve != null)
        {
            if (approve != approval) throw new Problem("DISC003", "Preview mismatch. Review the current proposal again.");
            Replace(path, bytes, updated);
        }
        return new(before, after, diff, approval, approve != null);
    }

    private static string Diff(string before, string after)
    {
        var left = before.Split('\n');
        var right = after.Split('\n');
        int first = 0, last = 0;
        while (first < left.Length && first < right.Length && left[first] == right[first]) first++;
        while (last < left.Length - first && last < right.Length - first && left[^(last + 1)] == right[^(last + 1)]) last++;
        var removed = left.Length - first - last;
        var added = right.Length - first - last;
        string Range(int count) => $"{(count == 0 ? first : first + 1)},{count}";
        return string.Join("\n", new[] { $"@@ -{Range(removed)} +{Range(added)} @@" }
            .Concat(left[first..^last].Select(l => "-" + l)).Concat(right[first..^last].Select(l => "+" + l)));
    }

    private static void Replace(string path, byte[] original, byte[] updated)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
                stream.Write(updated);
            }
            Configuration.PolicyPath(path);
            if (!File.ReadAllBytes(path).SequenceEqual(original))
                throw new Problem("DISC003", "Policy changed during discovery.");
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}

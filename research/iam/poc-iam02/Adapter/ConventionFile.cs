using Architecture.Reader;
using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace AuthorizationCoverage.AspNetCore;

// Opt in by passing text. No directory search, default filename, or product schema extension.
public static class ConventionFile
{
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];
    private static bool Matches(string text, string pattern) =>
        Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public static Expectations Parse(string text, DateOnly asOf)
    {
        try
        {
            var root = Node.Parse(text).Map("authorization")["authorization"]
                .Map("conventions", "basePath", "resources", "exceptions");
            var prefix = root.Has("basePath") ? root["basePath"].Text() : "/";
            if (prefix != "/" && !Matches(prefix, @"\A(/[a-zA-Z0-9_-]+)+\z")) throw new InvalidDataException();
            var values = root["conventions"];
            var verbs = Methods.Where(values.Has).ToArray();
            if (verbs.Length == 0) throw new InvalidDataException();
            values.Map(string.Join(" ", verbs));
            var rules = verbs.Select(m => new Convention(m, values[m].Text())).ToArray();
            if (rules.Any(r => !Matches(r.Template, @"\A\{resource\}\.[a-zA-Z0-9_-]+\z")))
                throw new InvalidDataException();
            var resources = root.Has("resources") ? root["resources"].Sequence().Select(ResourceEntry).ToArray() : [];
            var exceptions = root.Has("exceptions") ? root["exceptions"].Sequence().Select(ExceptionEntry).ToArray() : [];
            if (resources.DistinctBy(r => r.Segment).Count() != resources.Length ||
                exceptions.DistinctBy(a => (a.Method, a.Path)).Count() != exceptions.Length)
                throw new InvalidDataException();
            return new(prefix, rules, resources, exceptions, asOf);
        }
        catch (Exception e) when (e is SpecError or YamlException or InvalidDataException or ArgumentException)
        {
            // Unknown keys or malformed YAML must not silently disable an explicitly requested check.
            throw new InvalidDataException("Invalid IAM02 convention document");
        }
    }

    private static Resource ResourceEntry(Node node)
    {
        node.Map("segment name");
        var entry = new Resource(node["segment"].Text(), node["name"].Text());
        if (!Matches(entry.Name, @"\A[a-zA-Z0-9_-]+\z") || !Matches(entry.Segment, @"\A[a-zA-Z0-9_-]+\z"))
            throw new InvalidDataException();
        return entry;
    }

    private static Approval ExceptionEntry(Node node)
    {
        node.Map("method path access owner reason expires");
        node["access"].Require("anonymous");
        var method = node["method"].Text();
        var path = node["path"].Text();
        if (!Methods.Contains(method) || !path.StartsWith('/') || path.Contains('*') || path != path.Trim() ||
            !DateOnly.TryParseExact(node["expires"].Text(), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var expires)) throw new InvalidDataException();
        return new(method, path, node["owner"].Text(), node["reason"].Text(), expires);
    }
}

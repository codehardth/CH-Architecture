using Architecture.Reader;
using Resolution;
using System.Globalization;
using System.Text.RegularExpressions;
using YamlDotNet.Core;

namespace Study;

public static class PolicyFile
{
    private static readonly string[] Methods = ["GET", "POST", "PUT", "PATCH", "DELETE", "HEAD", "OPTIONS"];
    private static void Require(bool valid)
    {
        if (!valid) throw new InvalidDataException("Invalid policy");
    }

    private static string Match(string value, string pattern)
    {
        Require(Regex.IsMatch(value, @"\A" + pattern + @"\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking));
        return value;
    }

    private static string Id(Node node) => Match(node.Text(), "[a-z][a-z0-9-]{0,63}");
    private static string Label(Node node) => Match(node.Text(), @"[A-Za-z0-9_][A-Za-z0-9_.+-]*");
    private static string? Optional(Node node, string key) => node.Has(key) ? Label(node[key]) : null;

    public static DateOnly Date(string text) =>
        DateOnly.ParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None);

    public static Policy Parse(string text, Domain domain)
    {
        try
        {
            var root = Node.Parse(text).Map("version kind", "conventions", "exceptions");
            root["version"].Version();
            root["kind"].Require(domain == Domain.Http ? "http" : "messaging");
            Rule[] rules = root.Has("conventions")
                ? root["conventions"].Sequence().Select(x => Convention(x, domain)).ToArray() : [];
            Approval[] exceptions = root.Has("exceptions")
                ? root["exceptions"].Sequence().Select(x => ExceptionEntry(x, domain)).ToArray() : [];
            var ids = rules.Select(x => x.Id).Concat(exceptions.Select(x => x.Id)).ToArray();
            Require(ids.Length > 0 && ids.Distinct().Count() == ids.Length &&
                !ids.Contains(Resolver.DefaultHttp) && !ids.Contains(Resolver.DefaultMessaging));
            Require(exceptions.Select(x => x.Target).Distinct().Count() == exceptions.Length);
            foreach (var e in exceptions)
                Require(domain == Domain.Http && e.Rule == Resolver.DefaultHttp ||
                    rules.Any(r => r.Id == e.Rule && (domain == Domain.Http || r.Require == "durable-inbox")));
            return new(rules, exceptions);
        }
        catch (Exception e) when (e is SpecError or YamlException or InvalidDataException or ArgumentException or FormatException)
        {
            throw new InvalidDataException("Invalid policy");
        }
    }

    private static Rule Convention(Node n, Domain domain)
    {
        if (domain == Domain.Http)
        {
            n.Map("id method require", "prefix", "service");
            var method = n["method"].Text();
            Require(Methods.Contains(method));
            var prefix = n.Has("prefix") ? Match(n["prefix"].Text(), @"(?:/[A-Za-z0-9_-]+)+") : "/api";
            var template = Match(n["require"].Text(), @"(?:\{resource\}|[A-Za-z0-9_-]+)\.[A-Za-z0-9_-]+");
            return new(Id(n["id"]), new(domain, Optional(n, "service"), method, prefix), template);
        }
        n.Map("id require", "service", "engine", "queue", "contract");
        var mode = n["require"].Text();
        Require(mode is "inline" or "buffered" or "durable-inbox");
        return new(Id(n["id"]), Messaging(n), mode);
    }

    private static Scope Messaging(Node n)
    {
        var engine = Optional(n, "engine");
        Require(engine is null or "Wolverine" or "MassTransit");
        return new(Domain.Messaging, Optional(n, "service"), Engine: engine, Contract: Optional(n, "contract"),
            Queue: Optional(n, "queue"), Handler: Optional(n, "handler"));
    }

    private static Approval ExceptionEntry(Node n, Domain domain)
    {
        const string required = "id rule service allow owner reason expires ";
        Scope target;
        if (domain == Domain.Http)
        {
            n.Map(required + "method path");
            n["allow"].Require("anonymous");
            // Both values are compared literally. * names an endpoint without a method restriction, and a
            // template may contain a catch-all, an optional parameter or a constraint.
            var method = n["method"].Text();
            Require(method == Resolver.AnyMethod || Methods.Contains(method));
            var path = Match(n["path"].Text(),
                @"(?:/|(?:/(?:[A-Za-z0-9_.~-]|\{\*{0,2}[A-Za-z0-9_][^{}/\s]*\})+)+)");
            Require(!path.Split('/').Any(p => p is "." or ".."));
            target = new(domain, Label(n["service"]), method, path);
        }
        else
        {
            n.Map(required + "engine queue contract handler");
            Require(n["allow"].Text() is "inline" or "buffered");
            target = Messaging(n);
        }
        var owner = n["owner"].Text();
        var reason = n["reason"].Text();
        Require(owner.Trim() == owner && reason.Trim() == reason && owner != "*" &&
            !owner.Any(char.IsWhiteSpace) && !reason.Any(c => c is '\u2028' or '\u2029'));
        return new(Id(n["id"]), Id(n["rule"]), target, n["allow"].Text(), owner, reason, Date(n["expires"].Literal()));
    }
}

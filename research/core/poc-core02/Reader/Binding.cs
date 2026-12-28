using System.Text.RegularExpressions;
using Architecture.Specification;

namespace Architecture.Reader;

internal static class Binding
{
    private static readonly Regex Name = new(@"\A[A-Za-z_][A-Za-z0-9_]*(?:\.[A-Za-z_][A-Za-z0-9_]*)+\z",
        RegexOptions.NonBacktracking);

    private static string Symbol(this Node node)
    {
        var value = node.Text();
        return Name.IsMatch(value) ? value : throw node.Error("SPEC004", "Expected a qualified identifier");
    }

    private static string Relative(this Node node, bool project = false)
    {
        var value = node.Text();
        if (value.Contains('\\') || value.Contains(':') || value != value.Trim() ||
            value.Split('/').Any(s => s is "" or "." or "..") ||
            project && !Regex.IsMatch(value, @"\A[A-Za-z0-9_./-]+\.csproj\z"))
            throw node.Error("SPEC005", "Expected a canonical relative " + (project ? "project path" : "path"));
        return value;
    }

    private static Edges References(Node node)
    {
        var result = Edges.None;
        foreach (var item in node.Sequence())
        {
            var next = item.Choice(("Core", Edges.Core), ("Infrastructure", Edges.Infrastructure), ("Shell", Edges.Shell));
            if ((result & next) != 0) throw item.Error("SPEC006", "Duplicate reference");
            result |= next;
        }
        return result;
    }

    public static FcisV1 Fcis(Node root)
    {
        root.Map("version architecture layers expectedUses unions effects enforcement");
        root["version"].Version();
        root["architecture"].Require("functional-core-imperative-shell");
        var layers = root["layers"].Map("Core Infrastructure Shell");
        var uses = root["expectedUses"].Map("Core Infrastructure Shell");
        Project BindLayer(string role)
        {
            var layer = layers[role].Map("project assembly namespace dependencies" +
                (role == "Core" ? " purity immutability" : ""));
            return new(layer["project"].Relative(true), layer["assembly"].Symbol(), layer["namespace"].Symbol(),
                References(layer["dependencies"]), References(uses[role]));
        }

        var core = BindLayer("Core");
        layers["Core"]["purity"].Require("enforced");
        var unions = root["unions"].Map("exhaustiveMatching allowDiscardPattern allowInfrastructureCases allowMutableState");
        var effects = root["effects"].Map("entryPoint union representation execution");
        effects["execution"].Require("Shell");
        var policy = root["enforcement"].Map("violation unresolved unmappedProject");
        policy["violation"].Require("error");
        policy["unmappedProject"].Require("error");

        var spec = new FcisV1(core, BindLayer("Infrastructure"), BindLayer("Shell"),
            layers["Core"]["immutability"].Choice(("enforced", Immutability.Enforced), ("unchecked", Immutability.Unchecked)),
            new(unions["exhaustiveMatching"].Choice(("required", Matching.Required), ("optional", Matching.Optional)),
                unions["allowDiscardPattern"].Boolean(), unions["allowInfrastructureCases"].Boolean(),
                unions["allowMutableState"].Boolean()),
            new(effects["entryPoint"].Symbol(), effects["union"].Symbol(),
                effects["representation"].Choice(("data", Representation.Data), ("unchecked", Representation.Unchecked))),
            policy["unresolved"].Choice(("review", Unresolved.Review), ("block", Unresolved.Block)));
        if (Consistency.Validate(spec) is { } problem)
            throw problem.Path.Split('.').Aggregate(root, (node, part) => node[part]).Error("SPEC006", problem.Message);
        return spec;
    }

    private static StreamCheck Stream(Node node)
    {
        node.Map("contract capture address action");
        return new(node["contract"].Relative(), node["capture"].Relative(), node["address"].Text(),
            node["action"].Choice(("send", Direction.Send), ("receive", Direction.Receive)));
    }

    public static GateV1 Gate(Node root)
    {
        root.Map("version checks");
        root["version"].Version();
        var checks = root["checks"].Map("backend frontend database rest grpc sse ws");
        var backend = checks["backend"].Map("root policy");
        var frontend = checks["frontend"].Map("source policy");
        var database = checks["database"].Map("source policy layer");
        var rest = checks["rest"].Map("candidate response");
        var grpc = checks["grpc"].Map("baseline candidate policy");
        return new(
            new(backend["root"].Relative(), backend["policy"].Relative()),
            new(frontend["source"].Relative(), frontend["policy"].Relative()),
            new(database["source"].Relative(), database["policy"].Relative(),
                database["layer"].Choice(("Core", Layer.Core), ("Infrastructure", Layer.Infrastructure), ("Shell", Layer.Shell))),
            new(rest["candidate"].Relative(), rest["response"].Relative()),
            new(grpc["baseline"].Relative(), grpc["candidate"].Relative(), grpc["policy"].Relative()),
            Stream(checks["sse"]), Stream(checks["ws"]));
    }
}

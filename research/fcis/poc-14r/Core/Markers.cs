using System.Collections.Immutable;

namespace PureContracts;

public enum Standing { Contract, Namesake, Ambiguous, UnsupportedTarget }

/// <summary>Rivals differ by simple name or public key token. Version is evidence only. An unsigned assembly has an empty token.</summary>
public sealed record Identity(string Name, string Token, string Version);
/// <summary>One accessible type with a marker's metadata name, somewhere in the solution or its references.</summary>
public sealed record Candidate(string Type, Identity Assembly, bool IsAttribute, bool Platform);
/// <summary>An entry of purity.attributes. Assembly is null when the entry gives a type name only.</summary>
public sealed record Marker(string Type, string? Assembly);
public sealed record Ruling(Standing Standing, string Reason);

public static class Markers
{
    public const string Default = "System.Diagnostics.Contracts.PureAttribute";

    /// <summary>
    /// The framework assemblies that define the attribute: the reference pack, the runtime, .NET Standard and
    /// .NET Framework. A copy in source has the right name and the wrong home.
    /// </summary>
    public static bool IsFramework(string assembly, string token, bool inMetadata) => inMetadata && assembly switch
    {
        "System.Diagnostics.Contracts" => token == "b03f5f7f11d50a3a",
        "System.Private.CoreLib" => token == "7cec85d7bea7798e",
        "netstandard" => token == "cc7b13ffcd2ddd51",
        "mscorlib" => token == "b77a5c561934e089",
        _ => false
    };

    /// <summary>Reads "Namespace.Type" or "Namespace.Type, Assembly". Null means the entry is malformed.</summary>
    public static Marker? Parse(string entry)
    {
        var parts = entry.Split(',');
        if (parts.Length > 2) return null;
        var type = parts[0].Trim();
        if (type.Length == 0 || type.Contains(' ') || type.Contains('*') || type.Contains('+')) return null;
        if (parts.Length == 1) return new(type, null);
        var assembly = parts[1].Trim();
        return assembly.Length == 0 || assembly.Contains(' ') || assembly.Contains('=') ? null : new(type, assembly);
    }

    /// <summary>Why a configured entry cannot be used, or null. The default marker needs no entry.</summary>
    public static string? Problem(Marker marker, ImmutableArray<Candidate> candidates)
    {
        var found = Matching(marker, candidates);
        if (found.Length == 0) return marker is { Type: Default, Assembly: null } ? null : "not found";
        return found.Any(c => !c.IsAttribute) ? "not an attribute" : null;
    }

    /// <summary>
    /// Null when the attribute has nothing to do with purity. Only Contract establishes a declaration.
    /// Every other standing is reported, so that a marker nobody honors stays visible.
    /// </summary>
    public static Ruling? Judge(string type, Identity assembly, bool platform, bool supportedTarget,
        ImmutableArray<Marker> configured, ImmutableArray<Candidate> candidates)
    {
        var named = configured.Where(m => m.Type == type).ToImmutableArray();
        var pinned = named.Any(m => m.Assembly == assembly.Name);
        // A name-only entry for the default type means the framework's own attribute, never a copy of it.
        var open = type != Default && named.Any(m => m.Assembly == null);
        if (!(type == Default && platform) && !pinned && !open)
            return named.Length > 0 || type == Default ? new(Standing.Namesake, "declared by another assembly")
                : Simple(type) == "PureAttribute" || configured.Any(m => Simple(m.Type) == Simple(type))
                    ? new(Standing.Namesake, "type is not configured") : null;
        // A pinned name can still be shared by two assemblies with different keys.
        var rivals = platform && type == Default ? 1
            : Matching(new(type, pinned ? assembly.Name : null), candidates).Select(c => c.Assembly.Name + "/" + c.Assembly.Token).Distinct().Count();
        if (rivals > 1) return new(Standing.Ambiguous, "the configured name matches more than one assembly");
        return supportedTarget ? new(Standing.Contract, "") : new(Standing.UnsupportedTarget, "this target cannot carry a method contract");
    }

    static ImmutableArray<Candidate> Matching(Marker marker, ImmutableArray<Candidate> candidates) =>
        [.. candidates.Where(c => c.Type == marker.Type && (marker.Assembly == null || c.Assembly.Name == marker.Assembly))];

    // Shop.Outer+PureAttribute`1 is PureAttribute. Namespaces, nesting and arity stay in the metadata name.
    static string Simple(string type)
    {
        var name = type.Substring(type.LastIndexOf('.') + 1);
        name = name.Substring(name.LastIndexOf('+') + 1);
        var arity = name.IndexOf('`');
        return arity < 0 ? name : name.Substring(0, arity);
    }
}

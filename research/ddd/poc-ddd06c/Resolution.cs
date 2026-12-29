using System.Text.Json.Serialization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

internal sealed record Resolution(Marker Entry, string Status, string[] Matches)
{
    [JsonIgnore]
    public INamedTypeSymbol? Definition { get; init; }

    public bool IsMatch(INamedTypeSymbol ancestor) => Definition != null &&
        SymbolEqualityComparer.Default.Equals(Definition, ancestor.OriginalDefinition);

    // Type names and assembly names are resolved only once across the entire graph.
    // Separate projects can define the same fully qualified type even when no consumer references both.
    public static Resolution Resolve(Marker entry, CSharpCompilation[] projects)
    {
        var start = entry.Type.IndexOf('<');
        var metadata = start < 0 ? entry.Type : entry.Type[..start] + "`" + (entry.Type.Length - start - 1);
        var kind = entry.Kind == "interfaces" ? TypeKind.Interface : TypeKind.Class;
        var symbols = projects.Where(p => entry.Assembly == null || p.Assembly.Name == entry.Assembly)
            .Select(p => p.Assembly.GetTypeByMetadataName(metadata))
            .OfType<INamedTypeSymbol>().Where(t => t.TypeKind == kind)
            .ToArray();
        var matches = symbols.Select(Extract.Key).Order(StringComparer.Ordinal).ToArray();
        return new(entry, matches.Length switch { 0 => "missing", 1 => "resolved", _ => "ambiguous" }, matches)
        {
            Definition = symbols.Length == 1 ? symbols[0].OriginalDefinition : null
        };
    }

    public static IEnumerable<INamedTypeSymbol> Ancestors(INamedTypeSymbol type)
    {
        for (var t = type.BaseType; t != null && t.SpecialType != SpecialType.System_Object; t = t.BaseType)
            yield return t;
        foreach (var i in type.AllInterfaces) yield return i;
    }
}

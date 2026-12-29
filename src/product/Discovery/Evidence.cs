// Shared wire format between the compiler extension and the installed tool.
namespace Architecture.Discovery;

internal sealed record Marker(string Kind, string Type, string? Assembly, int Line);
internal sealed record Resolution(Marker Marker, string Status, string[] Matches);
internal sealed record Site(string File, int Line, int Column);
internal sealed record Fact(string Kind, string Detail, Site Site);
internal sealed record Subject(string Type, Fact[] Evidence);
internal sealed record Edge(string Owner, string Field, string Child, bool Fresh, Fact[] Evidence);
internal sealed record Inventory(string Assembly, Resolution[] Markers, Subject[] Types, Edge[] Edges, string SourceDigest);

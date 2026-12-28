namespace Architecture.Specification;

public sealed record Problem(string Path, string Message);

public static class Consistency
{
    public static Problem? Validate(FcisV1 spec)
    {
        var prefix = spec.Core.Namespace + ".";
        return Check(spec.Core, Edges.Core, "Core")
            ?? Check(spec.Infrastructure, Edges.Infrastructure, "Infrastructure")
            ?? Check(spec.Shell, Edges.Shell, "Shell")
            ?? Distinct(spec.Core, spec.Infrastructure, "Infrastructure")
            ?? Distinct(spec.Core, spec.Shell, "Shell")
            ?? Distinct(spec.Infrastructure, spec.Shell, "Shell")
            ?? Bind(spec.Effects.EntryPoint, prefix, "effects.entryPoint")
            ?? Bind(spec.Effects.Union, prefix, "effects.union");
    }

    private static Problem? Check(Project project, Edges self, string name)
    {
        if ((project.Allowed & self) != 0)
            return new("layers." + name + ".dependencies", "A layer cannot reference itself");
        if ((project.Expected & ~project.Allowed) != 0)
            return new("expectedUses." + name, "Expected uses must be a subset of allowed dependencies");
        return null;
    }

    private static Problem? Distinct(Project left, Project right, string name)
    {
        var path = "layers." + name;
        if (left.Assembly.ToUpperInvariant() == right.Assembly.ToUpperInvariant())
            return new(path + ".assembly", "Duplicate assembly");
        if (left.ProjectPath.ToUpperInvariant() == right.ProjectPath.ToUpperInvariant())
            return new(path + ".project", "Duplicate project");
        var a = left.Namespace.ToUpperInvariant() + ".";
        var b = right.Namespace.ToUpperInvariant() + ".";
        if (a.StartsWith(b, StringComparison.Ordinal) || b.StartsWith(a, StringComparison.Ordinal))
            return new(path + ".namespace", "Overlapping namespaces");
        return null;
    }

    private static Problem? Bind(string value, string prefix, string path) =>
        value.StartsWith(prefix, StringComparison.Ordinal) ? null : new(path, "Must bind within Core");
}

using System.Collections.Immutable;
using System.Text;
using Architecture.Reader;
using Microsoft.VisualStudio.SolutionPersistence.Model;
using Microsoft.VisualStudio.SolutionPersistence.Serializer;

namespace ChArch;

internal sealed record ProjectRule(string Project, ImmutableArray<string> Allowed);
internal sealed record SolutionPolicy(string FileName, ProjectRule[] Projects, Permission[] Permissions)
{
    // Solution paths are relative to their containing directory. Normalize them once at the shell.
    private static async Task<string[]> Members(string file)
    {
        var extension = Path.GetExtension(file);
        if (extension is not (".sln" or ".slnx"))
            throw new Problem("CLI002", "Select a .sln or .slnx file.");
        Configuration.Project(file, extension);
        var directory = Path.GetDirectoryName(Path.GetFullPath(file))!;
        var serializer = SolutionSerializers.GetSerializerByMoniker(file)!;
        SolutionModel model;
        try { model = await serializer.OpenAsync(file, CancellationToken.None); }
        catch (Exception e) when (e is SolutionException or FormatException or System.Xml.XmlException
                                    or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            throw new Problem("SPEC004", $"Cannot read solution {file}. {e.Message}");
        }
        if (model.SerializerExtension?.Tarnished == true || model.SolutionProjects.Count == 0)
            throw new Problem("SPEC004", $"Expected a valid, nonempty solution in {file}.");

        var paths = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var project in model.SolutionProjects)
        {
            var reference = project.FilePath.Replace('\\', '/');
            if (Path.IsPathRooted(reference) || reference.Contains(':') ||
                !reference.EndsWith(".csproj", StringComparison.Ordinal))
                throw new Problem("SPEC004", $"Unsupported solution project {reference}. Every member must be a relative .csproj.");
            var path = Path.GetRelativePath(".", Path.GetFullPath(reference, directory)).Replace(Path.DirectorySeparatorChar, '/');
            Configuration.Project(path);
            if (!paths.Add(path)) throw new Problem("SPEC006", "Duplicate solution project " + path);
        }
        return [.. paths];
    }

    public static async Task<SolutionPolicy> Read(Node root)
    {
        root.Map("version profile solution projects", "exceptions");
        root["version"].Version();
        root["profile"].Require("solution");
        var file = root["solution"].Text();
        string[] members;
        try { members = await Members(file); }
        catch (Problem e) { throw root["solution"].Error(e.Code, e.Message); }
        catch (IOException e) { throw root["solution"].Error("SPEC004", e.Message); }

        var rules = new Dictionary<string, ProjectRule>(StringComparer.Ordinal);
        var expected = members.ToHashSet(StringComparer.Ordinal);
        foreach (var entry in root["projects"].Sequence())
        {
            entry.Map("project allowProjects");
            var name = entry["project"].Text();
            if (!expected.Contains(name))
                throw entry["project"].Error("SPEC004", $"{name} is not in {file}");
            var allowed = Configuration.AllowedProjects(entry, name);
            foreach (var target in allowed)
                if (!expected.Contains(target))
                    throw entry["allowProjects"].Error("SPEC004", $"{target} is not in {file}");
            if (!rules.TryAdd(name, new(name, [.. allowed])))
                throw entry["project"].Error("SPEC006", "Duplicate project " + name);
        }
        var missing = members.Where(m => !rules.ContainsKey(m)).ToArray();
        if (missing.Length > 0)
            throw root["projects"].Error("SPEC003", "Missing policy for " + string.Join(", ", missing));
        var projects = members.Select(path => rules[path]).ToArray();
        return new(file, projects, Exceptions.Read(root, null, null, projects));
    }

    public static async Task Init(string file, string output)
    {
        Configuration.PolicyPath(output, creating: true);
        if (File.Exists(output))
        {
            var (root, _) = Configuration.Document(output);
            if (!Configuration.IsSolution(root) || (await Read(root)).FileName != file)
                throw new Problem("CLI003", "Existing policy has a different scope. Select a new --policy file.");
            return;
        }

        var members = await Members(file);
        var yaml = new StringBuilder("version: 1\nprofile: solution\nsolution: ")
            .Append(Configuration.Quote(file)).Append("\nprojects:\n");
        foreach (var path in members)
            yaml.Append("  - project: ").Append(Configuration.Quote(path)).Append("\n    allowProjects: []\n");
        var bytes = Encoding.UTF8.GetBytes(yaml.ToString());
        if (bytes.Length > 65536) throw new Problem("SPEC000", "Generated policy exceeds the 64 KiB limit.");
        using var stream = new FileStream(output, FileMode.CreateNew, FileAccess.Write);
        stream.Write(bytes);
    }
}

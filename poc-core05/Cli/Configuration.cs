using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Architecture.Reader;
using Architecture.Specification;

namespace ChArch;

internal sealed class Problem(string code, string message, Diagnostic[]? diagnostics = null) : Exception(message)
{
    public string Code => code;
    public Diagnostic[] Diagnostics => diagnostics ?? [];
}

internal sealed record Policy(string Project, Unresolved Unresolved, string[] AcceptedGenerators, Entity[] ReviewEntities);
internal sealed record Entity(string Name, int Line, int Column);

internal static class Configuration
{
    public const string FileName = "architecture.yaml";
    private const string Package = "CH.Architecture.Purity";
    public static readonly string Version = typeof(Configuration).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    // Do not walk through a symlink or let a manifest pass MSBuild switches or property separators.
    private static string Project(string path)
    {
        var parts = path.Split('/');
        if (!path.EndsWith(".csproj", StringComparison.Ordinal) || Path.IsPathRooted(path) ||
            path.StartsWith('-') || path.Any(c => char.IsControl(c) || "\\:;,=%$*?\"".Contains(c)) ||
            parts.Any(p => p is "" or "." or ".."))
            throw new Problem("CLI002", "Use a repository-relative .csproj path with forward slashes.");
        var current = ".";
        foreach (var part in parts)
        {
            current = Path.Combine(current, part);
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new Problem("CLI002", "Symlinks are unsupported in project paths.");
        }
        if (!File.Exists(path)) throw new Problem("CLI002", "Missing project " + path);
        return path;
    }

    private static IEnumerable<string> Discover(string directory)
    {
        foreach (var file in Directory.EnumerateFiles(directory, "*.csproj"))
            yield return Path.GetRelativePath(".", file).Replace('\\', '/');
        foreach (var sub in Directory.EnumerateDirectories(directory))
        {
            var name = Path.GetFileName(sub);
            if (name.StartsWith('.') || name is "bin" or "obj" or "node_modules" ||
                File.GetAttributes(sub).HasFlag(FileAttributes.ReparsePoint)) continue;
            foreach (var file in Discover(sub)) yield return file;
        }
    }

    private static string Select()
    {
        var files = Discover(".").ToArray();
        var core = files.Where(p => Path.GetFileNameWithoutExtension(p).Split('.')[^1]
            .Equals("Core", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (core.Length == 1) return core[0];
        if (files.Length == 1) return files[0];
        throw new Problem("CLI002", "Cannot identify one Core project. Use --project path/to/Core.csproj.");
    }

    private static Entity[] ReviewEntities(Node root)
    {
        if (!root.Has("purity")) return [];
        var purity = root["purity"].Map("profile", "entities");
        if (!purity["profile"].Choice(("strict", false), ("pragmatic", true)))
        {
            if (purity.Has("entities")) throw purity.Error("SPEC004", "Strict does not accept entity exceptions");
            return [];
        }
        purity.Map("profile entities");
        var names = new List<Entity>();
        foreach (var entry in purity["entities"].Sequence())
        {
            var name = entry.Text();
            if (name.Split('.').Any(s => s.Length == 0 || char.IsAsciiDigit(s[0]) ||
                s.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')))
                throw entry.Error("SPEC004", "Expected an exact entity type name");
            if (names.Any(e => e.Name == name)) throw entry.Error("SPEC006", "Duplicate entity");
            names.Add(new(name, (int)entry.At.Line, (int)entry.At.Column));
        }
        if (names.Count == 0) throw purity.Error("SPEC004", "Choose at least one entity");
        return [.. names];
    }

    public static (Policy Policy, byte[] Bytes) Read()
    {
        var file = new FileInfo(FileName);
        if (!file.Exists || file.LinkTarget != null || file.Length > 65536)
            throw new Problem("SPEC000", "Expected a regular architecture.yaml of at most 64 KiB. Run ch-arch init --template fcis.");
        var bytes = File.ReadAllBytes(FileName);
        var root = Node.Parse(Utf8.GetString(bytes).TrimStart('\uFEFF')).Map("version profile project unresolved", "acceptedGenerators", "purity");
        root["version"].Version();
        root["profile"].Require("fcis-core");
        var accepted = new List<string>();
        if (root.Has("acceptedGenerators"))
            foreach (var item in root["acceptedGenerators"].Sequence())
            {
                var name = item.Text();
                if (name.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
                    throw item.Error("SPEC004", "Expected a generator assembly name");
                if (accepted.Contains(name)) throw item.Error("SPEC006", "Duplicate generator");
                accepted.Add(name);
            }
        var policy = new Policy(Project(root["project"].Text()),
            root["unresolved"].Choice(("review", Unresolved.Review), ("block", Unresolved.Block)), [.. accepted], ReviewEntities(root));
        return (policy, bytes);
    }

    // Keep comments, formatting, BOM and line endings. Validate the XML before preparing either write.
    private static (string Original, string Updated) Prepare(string path)
    {
        var text = Utf8.GetString(File.ReadAllBytes(path));
        var doc = XDocument.Parse(text.TrimStart('\uFEFF'));
        if (doc.Root is not { Name.LocalName: "Project" } root || root.Name.Namespace != XNamespace.None ||
            root.Attribute("Sdk") == null || doc.DocumentType != null ||
            doc.Declaration?.Encoding is string enc && !enc.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            throw new Problem("CLI003", "Expected a UTF-8 SDK-style project.");
        if (root.Descendants("TargetFrameworks").Any())
            throw new Problem("CLI003", "Select a single-target Core project.");
        // This template pins the package in the project. Leave central version policies untouched.
        for (var dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Directory.Packages.props")))
                throw new Problem("CLI003", "Central package management is unsupported by this template.");
        var refs = root.Descendants("PackageReference")
            .Where(e => e.Attributes().Any(a => a.Value.Equals(Package, StringComparison.OrdinalIgnoreCase))).ToArray();
        var version = $"[{Version}]";
        if (refs.Length != 0)
        {
            if (refs is [var package] && (string?)package.Attribute("Include") == Package &&
                (string?)package.Attribute("Version") == version && (string?)package.Attribute("PrivateAssets") == "all" &&
                package.Attributes().Count() == 3 && !package.HasElements &&
                package.Parent?.Name == "ItemGroup" && package.Parent.Parent == root &&
                package.Parent.Attribute("Condition") == null)
                return (text, text);
            throw new Problem("CLI003", $"Conflicting analyzer reference. This CLI needs {Package} with Version=\"{version}\". Update or remove the existing reference, then rerun ch-arch init --template fcis.");
        }
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var item = $"  <ItemGroup>{nl}    <PackageReference Include=\"{Package}\" Version=\"{version}\" PrivateAssets=\"all\" />{nl}  </ItemGroup>{nl}";
        var end = text.LastIndexOf("</Project>", StringComparison.Ordinal);
        string updated;
        if (root.IsEmpty)
        {
            var slash = text.LastIndexOf("/>", StringComparison.Ordinal);
            updated = text[..slash] + ">" + nl + item + "</Project>" + text[(slash + 2)..];
        }
        else if (end >= 0)
            updated = text.Insert(end, (end > 0 && text[end - 1] == '\n' ? "" : nl) + item);
        else throw new Problem("CLI003", "Unsupported project closing tag.");
        var changed = XDocument.Parse(updated.TrimStart('\uFEFF')).Root!;
        if (!changed.Elements("ItemGroup").Elements("PackageReference").Any(e => (string?)e.Attribute("Include") == Package))
            throw new Problem("CLI003", "Could not add analyzer reference safely.");
        return (text, updated);
    }

    public static void RequireReference(string project)
    {
        var (before, after) = Prepare(project);
        if (before != after) throw new Problem("AR006", $"Missing {Package}. Run ch-arch init --template fcis.");
    }

    public static string Init(string? selected)
    {
        var existing = File.Exists(FileName) ? Read().Policy : null;
        var project = Project(selected ?? existing?.Project ?? Select());
        if (existing != null && existing.Project != project)
            throw new Problem("CLI003", "Existing policy selects a different project.");
        var (before, after) = Prepare(project);
        var staged = project + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var created = false;
        try
        {
            if (before != after)
            {
                File.WriteAllText(staged, after, Utf8);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(staged, File.GetUnixFileMode(project));
            }
            if (existing == null)
            {
                using var file = new FileStream(FileName, FileMode.CreateNew, FileAccess.Write);
                created = true;
                file.Write(Utf8.GetBytes($"version: 1\nprofile: fcis-core\nproject: {JsonSerializer.Serialize(project)}\nunresolved: review\n"));
            }
            if (before != after) File.Move(staged, project, overwrite: true);
            return project;
        }
        catch
        {
            if (created) File.Delete(FileName);
            throw;
        }
        finally { File.Delete(staged); }
    }
}

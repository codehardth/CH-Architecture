using System.Diagnostics;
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

    private static readonly string Pinned = $"[{Version}]";

    // What NuGet will do with a reference, including everything that imported files decide.
    private sealed record Packages(bool Managed, bool Override, string[] Central, string File);

    private static async Task<Packages> Evaluate(string project)
    {
        using var child = Process.Start(new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "msbuild", project, "-nologo", "-getItem:PackageVersion",
                "-getProperty:TargetFrameworks,ManagePackageVersionsCentrally,CentralPackageVersionOverrideEnabled,DirectoryPackagesPropsPath" }
        }) ?? throw new Problem("CLI003", "Could not start dotnet msbuild.");
        var output = child.StandardOutput.ReadToEndAsync();
        await Task.WhenAll(output, child.StandardError.BaseStream.CopyToAsync(Stream.Null), child.WaitForExitAsync());
        if (child.ExitCode != 0)
            throw new Problem("CLI003", "Could not evaluate " + project + ". " + (Compiler.FirstError(await output) ?? "Run dotnet build on it first."));
        using var doc = JsonDocument.Parse(await output);
        string Property(string name) => doc.RootElement.GetProperty("Properties").GetProperty(name).GetString() ?? "";
        if (Property("TargetFrameworks").Length != 0) throw new Problem("CLI003", "Select a single-target Core project.");
        return new(Property("ManagePackageVersionsCentrally").Equals("true", StringComparison.OrdinalIgnoreCase),
            !Property("CentralPackageVersionOverrideEnabled").Equals("false", StringComparison.OrdinalIgnoreCase),
            [.. doc.RootElement.GetProperty("Items").GetProperty("PackageVersion").EnumerateArray()
                .Where(i => Package.Equals(i.GetProperty("Identity").GetString(), StringComparison.OrdinalIgnoreCase))
                .Select(i => i.TryGetProperty("Version", out var v) ? v.GetString() ?? "" : "")],
            Property("DirectoryPackagesPropsPath") is { Length: > 0 } file
                ? Path.GetRelativePath(".", file).Replace('\\', '/') : "Directory.Packages.props");
    }

    private static (string Text, XElement Root) Load(string path)
    {
        var text = Utf8.GetString(File.ReadAllBytes(path));
        var doc = XDocument.Parse(text.TrimStart('\uFEFF'));
        if (doc.Root is not { Name.LocalName: "Project" } root || root.Name.Namespace != XNamespace.None ||
            root.Attribute("Sdk") == null || doc.DocumentType != null ||
            doc.Declaration?.Encoding is string enc && !enc.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            throw new Problem("CLI003", "Expected a UTF-8 SDK-style project.");
        if (root.Descendants("TargetFrameworks").Any())
            throw new Problem("CLI003", "Select a single-target Core project.");
        return (text, root);
    }

    // The attribute that pins the version: Version, VersionOverride, or empty when Directory.Packages.props does.
    // Null means there is no reference yet.
    private static string? Reference(XElement root)
    {
        var refs = root.Descendants("PackageReference")
            .Where(e => e.Attributes().Any(a => a.Value.Equals(Package, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (refs.Length == 0) return null;
        if (refs is [var package] && (string?)package.Attribute("Include") == Package &&
            (string?)package.Attribute("PrivateAssets") == "all" && !package.HasElements &&
            package.Parent?.Name == "ItemGroup" && package.Parent.Parent == root && package.Parent.Attribute("Condition") == null)
        {
            var rest = package.Attributes().Where(a => a.Name != "Include" && a.Name != "PrivateAssets").ToArray();
            if (rest.Length == 0) return "";
            if (rest is [var pin] && pin.Name.ToString() is "Version" or "VersionOverride" && rest[0].Value == Pinned)
                return rest[0].Name.ToString();
        }
        throw Conflict("the existing reference in the project");
    }

    private static Problem Conflict(string where) => new("CLI003",
        $"This CLI needs {Package} at version {Pinned}. Update or remove {where}, then rerun ch-arch init --template fcis.");

    // Keep comments, formatting, BOM and line endings. Validate the XML before preparing either write.
    private static async Task<(string Original, string Updated)> Prepare(string path)
    {
        var (text, root) = Load(path);
        var existing = Reference(root);
        var packages = await Evaluate(path);
        if (packages.Central.Any(v => v != Pinned)) throw Conflict("its entry in " + packages.File);
        // A central entry wins because the team put it there. Otherwise pin in the project and leave shared files alone.
        var pin = !packages.Managed ? "Version" : packages.Central.Length > 0 ? "" : "VersionOverride";
        if (pin == "VersionOverride" && !packages.Override)
            throw new Problem("CLI003", $"Version overrides are disabled here. Add <PackageVersion Include=\"{Package}\" Version=\"{Pinned}\" /> to {packages.File}, then rerun ch-arch init --template fcis.");
        if (existing == pin || existing == "VersionOverride" && packages is { Managed: true, Override: true }) return (text, text);
        if (existing != null) throw Conflict("the existing reference in the project");

        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var version = pin.Length == 0 ? "" : $" {pin}=\"{Pinned}\"";
        var item = $"  <ItemGroup>{nl}    <PackageReference Include=\"{Package}\"{version} PrivateAssets=\"all\" />{nl}  </ItemGroup>{nl}";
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
        if (Reference(XDocument.Parse(updated.TrimStart('\uFEFF')).Root!) != pin)
            throw new Problem("CLI003", "Could not add analyzer reference safely.");
        return (text, updated);
    }

    public static async Task RequireReference(string project)
    {
        var pin = Reference(Load(project).Root) ??
            throw new Problem("AR006", $"Missing {Package}. Run ch-arch init --template fcis.");
        // The project file alone cannot show a version that lives in Directory.Packages.props.
        if (pin.Length != 0) return;
        var packages = await Evaluate(project);
        if (!packages.Managed || packages.Central.Length == 0 || packages.Central.Any(v => v != Pinned))
            throw Conflict("its entry in " + packages.File);
    }

    public static async Task<string> Init(string? selected)
    {
        var existing = File.Exists(FileName) ? Read().Policy : null;
        var project = Project(selected ?? existing?.Project ?? Select());
        if (existing != null && existing.Project != project)
            throw new Problem("CLI003", "Existing policy selects a different project.");
        var (before, after) = await Prepare(project);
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

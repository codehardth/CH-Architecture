using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;
using Architecture.Reader;
using Architecture.Policy;

namespace ChArch;

internal sealed class Problem(string code, string message, Diagnostic[]? diagnostics = null) : Exception(message)
{
    public string Code => code;
    public Diagnostic[] Diagnostics => diagnostics ?? [];
}

internal sealed record Policy(string Project, Unresolved Unresolved, string[] AcceptedGenerators, Entity[] ReviewEntities,
    string PolicyFile, string[]? AllowedProjects, [property: JsonIgnore] Permission[] Permissions);
internal sealed record Entity(string Name, int Line, int Column);

internal static class Configuration
{
    public const string FileName = "architecture.yaml";
    internal const string Package = "CH.Architecture.Purity";
    public static readonly string Version = typeof(Configuration).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    private static readonly UTF8Encoding Utf8 = new(false, true);

    // Do not walk through a symlink or let a manifest pass MSBuild switches or property separators.
    internal static string Project(string path, string extension = ".csproj")
    {
        var parts = path.Split('/');
        if (!path.EndsWith(extension, StringComparison.Ordinal) || Path.IsPathRooted(path) ||
            path.StartsWith('-') || path.Any(c => char.IsControl(c) || "\\:;,=%$*?\"".Contains(c)) ||
            parts.Any(p => p is "" or "." or ".."))
            throw new Problem("CLI002", $"Use a repository-relative {extension} path with forward slashes.");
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

    internal static string[] AllowedProjects(Node dependencies, string project)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in dependencies["allowProjects"].Sequence())
        {
            var path = item.Text();
            try { Project(path); }
            catch (Exception e) when (e is Problem or IOException or UnauthorizedAccessException)
            {
                throw item.Error("SPEC004", "Expected an existing repository-relative .csproj without symlinks");
            }
            if (path == project) throw item.Error("SPEC004", "A project cannot reference itself");
            if (!allowed.Add(path)) throw item.Error("SPEC006", "Duplicate allowed project");
        }
        return [.. allowed];
    }

    internal static void PolicyPath(string path, bool creating = false)
    {
        var parts = path.Split('/');
        if (Path.IsPathRooted(path) || path.StartsWith('-') || path.Any(c => char.IsControl(c) || c is '\\' or ':') ||
            parts.Any(p => p is "" or "." or "..") ||
            !(path.EndsWith(".yaml", StringComparison.Ordinal) || path.EndsWith(".yml", StringComparison.Ordinal)))
            throw new Problem("CLI002", "Use a repository-relative YAML policy path with forward slashes.");
        var hint = path == FileName ? " Run ch-arch init --template fcis." : "";
        var current = ".";
        for (int i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            if (File.Exists(current) || Directory.Exists(current))
            {
                if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                    throw new Problem("CLI002", "Symlinks are unsupported in policy paths.");
            }
            else if (creating && i == parts.Length - 1) return;
            else if (creating) throw new Problem("SPEC000", $"Missing folder {string.Join('/', parts[..(i + 1)])}. Create it first.");
            else throw new Problem("SPEC000", $"Missing {path}.{hint}");
        }
        var file = new FileInfo(path);
        if (!file.Exists || file.Length > 65536)
            throw new Problem("SPEC000", $"Expected a regular {path} of at most 64 KiB.{hint}");
    }

    internal static (Node Root, byte[] Bytes) Document(string path)
    {
        PolicyPath(path);
        var bytes = File.ReadAllBytes(path);
        return (Node.Parse(Utf8.GetString(bytes).TrimStart('\uFEFF')), bytes);
    }

    public static (Policy Policy, byte[] Bytes) Read(string path = FileName)
    {
        var (root, bytes) = Document(path);
        return (Core(root, path), bytes);
    }

    // Choose the reader by profile first. Otherwise a misspelled profile is reported as an unknown key.
    internal static bool IsSolution(Node root) => root.Has("profile")
        ? root["profile"].Choice(("fcis-core", false), ("solution", true)) : root.Has("solution");

    // Accepted paths contain no quotes, backslashes or control characters, so they need no escapes.
    internal static string Quote(string path) => $"\"{path}\"";

    internal static Policy Core(Node root, string path)
    {
        root.Map("version profile project unresolved", "acceptedGenerators", "purity", "dependencies", "exceptions", "ddd");
        DiscoveryPolicy.Markers(root);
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
        var projectNode = root["project"];
        string project;
        try { project = Project(projectNode.Text()); }
        catch (Problem e) { throw projectNode.Error(e.Code, e.Message); }
        catch (IOException) { throw projectNode.Error("CLI002", "Missing or unreadable project " + projectNode.Text()); }
        var allowed = root.Has("dependencies") ? AllowedProjects(root["dependencies"].Map("allowProjects"), project) : null;
        return new Policy(project,
            root["unresolved"].Choice(("review", Unresolved.Review), ("block", Unresolved.Block)), [.. accepted],
            ReviewEntities(root), path, allowed, Exceptions.Read(root, project, allowed));
    }

    private static readonly string Pinned = $"[{Version}]";

    // What NuGet will do with a reference, including everything that imported files decide.
    private sealed record Packages(bool Managed, bool Override, bool HasCentralVersion, string File, bool HasReference);

    // MSBuild metadata names are case-insensitive. JSON preserves the author's casing.
    internal static string? Metadata(JsonElement item, string name)
    {
        foreach (var property in item.EnumerateObject())
            if (name.Equals(property.Name, StringComparison.OrdinalIgnoreCase)) return property.Value.GetString();
        return null;
    }

    private static bool Compatible(JsonElement reference, bool managed, bool overrides, bool hasCentralVersion)
    {
        if (!"all".Equals(Metadata(reference, "PrivateAssets"), StringComparison.OrdinalIgnoreCase)) return false;
        var include = (Metadata(reference, "IncludeAssets") ?? "all").Split(';', StringSplitOptions.TrimEntries);
        var exclude = (Metadata(reference, "ExcludeAssets") ?? "").Split(';', StringSplitOptions.TrimEntries);
        bool Allows(string asset) =>
            (include.Contains("all", StringComparer.OrdinalIgnoreCase) || include.Contains(asset, StringComparer.OrdinalIgnoreCase)) &&
            !exclude.Contains("all", StringComparer.OrdinalIgnoreCase) && !exclude.Contains(asset, StringComparer.OrdinalIgnoreCase);
        if (!Allows("build") || !Allows("analyzers")) return false;
        var version = Metadata(reference, "Version");
        var replacement = Metadata(reference, "VersionOverride");
        if (!managed) return version == Pinned && string.IsNullOrEmpty(replacement);
        if (!string.IsNullOrEmpty(version)) return false;
        return string.IsNullOrEmpty(replacement) ? hasCentralVersion : overrides && replacement == Pinned;
    }

    private static async Task<Packages> Evaluate(string project)
    {
        using var child = Process.Start(new ProcessStartInfo("dotnet")
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
            ArgumentList = { "msbuild", project, "-nologo", "-p:Configuration=Release", "-getItem:PackageVersion,PackageReference",
                "-getProperty:TargetFrameworks,ManagePackageVersionsCentrally,CentralPackageVersionOverrideEnabled,DirectoryPackagesPropsPath" }
        }) ?? throw new Problem("CLI003", "Could not start dotnet msbuild.");
        var output = child.StandardOutput.ReadToEndAsync();
        var error = Compiler.ReadError(child.StandardError);
        await Task.WhenAll(output, error, child.WaitForExitAsync());
        if (child.ExitCode != 0)
            throw new Problem("CLI003", "Could not evaluate " + project + ". " +
                (await error ?? Compiler.FirstError(await output) ?? "Run dotnet build on it first."));
        using var doc = JsonDocument.Parse(await output);
        string Property(string name) => doc.RootElement.GetProperty("Properties").GetProperty(name).GetString() ?? "";
        if (Property("TargetFrameworks").Length != 0) throw new Problem("CLI003", "Select a single-target Core project.");
        var managed = Property("ManagePackageVersionsCentrally").Equals("true", StringComparison.OrdinalIgnoreCase);
        var overrides = !Property("CentralPackageVersionOverrideEnabled").Equals("false", StringComparison.OrdinalIgnoreCase);
        var file = Property("DirectoryPackagesPropsPath") is { Length: > 0 } path
            ? Path.GetRelativePath(".", path).Replace('\\', '/') : "Directory.Packages.props";
        IEnumerable<JsonElement> Matching(string type) => doc.RootElement.GetProperty("Items").GetProperty(type)
            .EnumerateArray().Where(i => Package.Equals(Metadata(i, "Identity"), StringComparison.OrdinalIgnoreCase));
        var central = managed ? Matching("PackageVersion").Select(i => Metadata(i, "Version") ?? "").ToArray() : [];
        if (central.Length > 1 || central.Any(v => v != Pinned)) throw Conflict("its entry in " + file);
        // NuGet also expands GlobalPackageReference into these two item groups.
        var references = Matching("PackageReference").ToArray();
        if (references.Length > 1 || references.Any(r => !Compatible(r, managed, overrides, central.Length == 1)))
            throw Conflict("the evaluated PackageReference in the project or its imports");
        return new(managed, overrides, central.Length == 1, file, references.Length == 1);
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
            if (rest is [var pin] && pin.Value == Pinned)
            {
                if ("Version".Equals(pin.Name.ToString(), StringComparison.OrdinalIgnoreCase)) return "Version";
                if ("VersionOverride".Equals(pin.Name.ToString(), StringComparison.OrdinalIgnoreCase)) return "VersionOverride";
            }
        }
        throw Conflict("the existing reference in the project");
    }

    private static Problem Conflict(string where) => new("CLI003",
        $"This CLI needs {Package} at version {Pinned}. Update or remove {where}, then rerun ch-arch init --template fcis.");

    // A central entry wins because the team put it there. Otherwise pin in the project and leave shared files alone.
    private static string Pin(Packages packages) =>
        !packages.Managed ? "Version" : packages.HasCentralVersion ? "" : "VersionOverride";

    private static string Element(string pin) =>
        $"<PackageReference Include=\"{Package}\"{(pin.Length == 0 ? "" : $" {pin}=\"{Pinned}\"")} PrivateAssets=\"all\" />";

    private static readonly string CentralEntry = $"<PackageVersion Include=\"{Package}\" Version=\"{Pinned}\" />";

    // Keep comments, formatting, BOM and line endings. Validate the XML before preparing either write.
    private static async Task<(string Original, string Updated)> Prepare(string path)
    {
        var (text, root) = Load(path);
        var existing = Reference(root);
        var packages = await Evaluate(path);
        if (packages.HasReference) return (text, text);
        if (existing != null) throw Conflict("the inactive reference in the project");
        var pin = Pin(packages);
        if (pin == "VersionOverride" && !packages.Override)
            throw new Problem("CLI003", $"Version overrides are disabled here. Add {CentralEntry} to {packages.File}, then rerun ch-arch init --template fcis.");

        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var item = $"  <ItemGroup>{nl}    {Element(pin)}{nl}  </ItemGroup>{nl}";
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

    private static Task<Packages> InspectReference(string project)
    {
        Reference(Load(project).Root);
        return Evaluate(project);
    }

    internal static async Task<bool> HasReference(string project) => (await InspectReference(project)).HasReference;

    public static async Task RequireReference(Policy policy)
    {
        var packages = await InspectReference(policy.Project);
        if (packages.HasReference) return;
        if (policy.PolicyFile == FileName)
            throw new Problem("AR006", $"Missing {Package}. Run ch-arch init --template fcis.");
        // Init only configures the project in the default policy.
        var pin = Pin(packages);
        var central = pin == "VersionOverride" && !packages.Override;
        throw new Problem("AR006", $"Missing {Package} in {policy.Project}. Add {Element(central ? "" : pin)} to that project" +
            (central ? $" and {CentralEntry} to {packages.File}." : "."));
    }

    public static async Task<string> Init(string? selected)
    {
        Policy? existing = null;
        if (File.Exists(FileName))
        {
            var root = Document(FileName).Root;
            if (IsSolution(root))
                throw new Problem("CLI003", $"{FileName} holds a solution policy. Rename it, for example to solution.yaml, " +
                    "and select it with --policy. Then rerun ch-arch init --template fcis.");
            existing = Core(root, FileName);
        }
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
                file.Write(Utf8.GetBytes($"version: 1\nprofile: fcis-core\nproject: {Quote(project)}\nunresolved: review\n"));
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

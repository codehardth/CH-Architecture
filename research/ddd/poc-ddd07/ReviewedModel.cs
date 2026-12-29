using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;
using Discovery;

internal sealed record Mapping(string File, string Sha256);
internal sealed record ReviewedModel(string ReviewedBy, Link[] Boundaries,
    ReferenceRule[] ForbiddenReferences, Mapping[] Mappings)
{
    public static ReviewedModel Load(string? path, Link[] links, Entity[] entities)
    {
        if (path == null) return new("", [], [], []);
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true,
            AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
        };
        var model = JsonSerializer.Deserialize<ReviewedModel>(File.ReadAllBytes(path), options);
        bool Root(string key) => entities.Any(e => e.Type == key && e.RootStatus != "Uncertain");
        if (model == null || string.IsNullOrWhiteSpace(model.ReviewedBy) ||
            model.Boundaries.Any(l => l == null || !links.Contains(l) || !Root(l.Owner)) ||
            model.ForbiddenReferences.Any(r => r == null || r.From == r.To || !Root(r.From) || !Root(r.To)) ||
            model.Mappings.Any(m => m == null || string.IsNullOrWhiteSpace(m.File)) ||
            model.Boundaries.Distinct().Count() != model.Boundaries.Length ||
            model.ForbiddenReferences.Distinct().Count() != model.ForbiddenReferences.Length ||
            model.Mappings.Select(m => m.File).Distinct().Count() != model.Mappings.Length)
            throw new InvalidDataException("Expected unique, reviewed boundaries and known root symbols");
        return model;
    }

    // A reviewer pins the mapping bytes. Only consume paths already discovered under the input root.
    public IEnumerable<Observation> Cascades(string root, IEnumerable<string> files, Link[] links)
    {
        if (Mappings.Length == 0) yield break;
        var inputs = files.ToDictionary(p => Path.GetRelativePath(root, p).Replace('\\', '/'));
        XNamespace ns = "urn:nhibernate-mapping-2.2";
        foreach (var pin in Mappings)
        {
            if (!inputs.TryGetValue(pin.File, out var file)) throw new InvalidDataException("Missing reviewed mapping");
            var bytes = File.ReadAllBytes(file);
            if (!Convert.ToHexStringLower(SHA256.HashData(bytes)).Equals(pin.Sha256, StringComparison.Ordinal))
                throw new InvalidDataException("Mapping changed since review");
            using var reader = XmlReader.Create(new MemoryStream(bytes), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit });
            var document = XDocument.Load(reader, LoadOptions.SetLineInfo);
            var map = document.Root;
            if (map?.Name != ns + "hibernate-mapping") throw new InvalidDataException("Expected mapping document");
            var assembly = (string?)map.Attribute("assembly");
            foreach (var entity in map.Elements(ns + "class"))
            foreach (var bag in entity.Elements(ns + "bag"))
            {
                var children = bag.Elements(ns + "one-to-many").ToArray();
                if (children.Length != 1 || (string?)bag.Attribute("access") != "field" ||
                    (string?)bag.Attribute("cascade") is not ("all" or "all-delete-orphan" or "save-update")) continue;
                var link = new Link(assembly + "/" + (string?)entity.Attribute("name"),
                    (string?)bag.Attribute("name") ?? "", assembly + "/" + (string?)children[0].Attribute("class"));
                if (!links.Contains(link)) continue;
                var line = (IXmlLineInfo)bag;
                yield return new(link, "mapping", "cascade", pin.File, line.LineNumber, line.LinePosition);
            }
        }
    }
}

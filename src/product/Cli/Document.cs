using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Architecture.Reader;

internal sealed class SpecError(string code, string path, Mark mark, string message) : Exception(message)
{
    public string Code => code;
    public string Path => path;
    public Mark At => mark;
}

// Keep source marks until semantic checks finish. Never deserialize YAML into arbitrary CLR types.
internal sealed class Node(string path, ParsingEvent token)
{
    private readonly Dictionary<string, Node> fields = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Mark> keys = new(StringComparer.Ordinal);
    private readonly List<Node> items = [];
    public Node this[string key] => fields[key];
    public Mark At => token.Start;
    public Mark End => token.End;
    public bool IsMapping => token is MappingStart;
    public bool Flow => token is MappingStart { Style: MappingStyle.Flow } or SequenceStart { Style: SequenceStyle.Flow };
    public SpecError Error(string code, string message) => new(code, path, token.Start, message);
    private string Child(string key) => path == "$" ? key : path + "." + key;

    public static Node Parse(string text)
    {
        var parser = new Parser(new StringReader(text));
        try { return ReadDocument(parser); }
        // YamlDotNet 18.1.2 can throw this instead of YamlException when a flow collection is left open.
        catch (InvalidOperationException)
        {
            throw new SpecError("SPEC001", "$", parser.Current?.End ?? Mark.Empty, "Invalid YAML document");
        }
    }

    private static Node ReadDocument(Parser parser)
    {
        parser.Consume<StreamStart>();
        parser.Consume<DocumentStart>();
        var root = Read(parser, "$", 0);
        parser.Consume<DocumentEnd>();
        if (!parser.Accept<StreamEnd>(out _))
            throw new SpecError("SPEC001", "$", parser.Current!.Start, "Expected exactly one YAML document");
        return root;
    }

    private static void PlainNode(ParsingEvent current, string path)
    {
        if (current is AnchorAlias || current is NodeEvent n && (!n.Tag.IsEmpty || !n.Anchor.IsEmpty))
            throw new SpecError("SPEC001", path, current.Start, "Tags, anchors and aliases are unsupported");
    }

    private static Node Read(IParser parser, string path, int depth)
    {
        var token = parser.Current!;
        var node = new Node(path, token);
        if (depth > 12) throw node.Error("SPEC001", "Maximum depth is 12");
        PlainNode(token, path);
        if (parser.TryConsume<MappingStart>(out _))
        {
            while (!parser.TryConsume<MappingEnd>(out _))
            {
                PlainNode(parser.Current!, path);
                var key = parser.Consume<Scalar>();
                var child = node.Child(key.Value);
                if (key.Value == "<<") throw new SpecError("SPEC001", child, key.Start, "Merge keys are unsupported");
                if (!node.keys.TryAdd(key.Value, key.Start))
                    throw new SpecError("SPEC002", child, key.Start, "Duplicate key");
                node.fields.Add(key.Value, Read(parser, child, depth + 1));
            }
        }
        else if (parser.TryConsume<SequenceStart>(out _))
        {
            while (!parser.TryConsume<SequenceEnd>(out _))
                node.items.Add(Read(parser, $"{path}[{node.items.Count}]", depth + 1));
        }
        else parser.Consume<Scalar>();
        return node;
    }

    public bool Has(string key) => fields.ContainsKey(key);

    public Node Map(string required, params string[] optional)
    {
        if (token is not MappingStart) throw Error("SPEC004", "Expected mapping");
        var names = required.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        foreach (var (key, mark) in keys)
            if (!names.Contains(key) && !optional.Contains(key)) throw new SpecError("SPEC003", Child(key), mark, "Unknown key");
        foreach (var name in names)
            if (!fields.ContainsKey(name))
                throw new SpecError("SPEC003", Child(name), token.Start, "Missing required key");
        return this;
    }

    public IEnumerable<Node> Sequence() => token is SequenceStart ? items : throw Error("SPEC004", "Expected list");

    public void Version()
    {
        if (token is not Scalar { Style: ScalarStyle.Plain, Value: "1" })
            throw Error("SPEC004", "Expected unquoted version 1");
    }

    public bool Boolean() => token switch
    {
        Scalar { Style: ScalarStyle.Plain, Value: "true" } => true,
        Scalar { Style: ScalarStyle.Plain, Value: "false" } => false,
        _ => throw Error("SPEC004", "Expected unquoted true or false")
    };

    // Conservative plain scalars avoid YAML 1.1/1.2 type disagreements. Quote ambiguous strings.
    private static readonly Regex Ambiguous = new(
        @"\A(?:~|null|true|false|yes|no|on|off|[-+]?\.inf|\.nan|[-+]?(?:[0-9]|\.[0-9]).*)\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    // Dates and digests have exact grammars of their own and may begin with digits.
    public string Literal() => token is Scalar value ? value.Value : throw Error("SPEC004", "Expected scalar");

    public string Text()
    {
        if (token is not Scalar value || string.IsNullOrWhiteSpace(value.Value)
            || value.Value.Any(char.IsControl)
            || value.Style == ScalarStyle.Plain && Ambiguous.IsMatch(value.Value))
            throw Error("SPEC004", "Expected nonempty string, quote ambiguous scalars");
        return value.Value;
    }

    public void Require(string literal)
    {
        if (Text() != literal) throw Error("SPEC004", "Expected " + literal);
    }

    public T Choice<T>(params (string Name, T Value)[] options)
    {
        var value = Text();
        foreach (var option in options)
            if (option.Name == value) return option.Value;
        throw Error("SPEC004", "Expected one of " + string.Join(", ", options.Select(o => o.Name)));
    }
}

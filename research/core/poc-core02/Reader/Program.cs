using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Architecture.Reader;
using YamlDotNet.Core;

var json = new JsonSerializerOptions(JsonSerializerDefaults.General)
{
    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    Converters = { new JsonStringEnumConverter() }
};

int Fail(string code, string path, string message, Mark mark = default)
{
    var diagnostic = new { code, path, line = Math.Max(1, mark.Line), column = Math.Max(1, mark.Column), message };
    Console.WriteLine(JsonSerializer.Serialize(new { status = "check-failed", diagnostic }, json));
    return 2;
}

if (args is not ["fcis" or "gate", _])
    return Fail("SPEC000", "$", "Usage: Reader (fcis|gate) <architecture.yaml>");

try
{
    const int limit = 64 * 1024;
    using var file = File.OpenRead(args[1]);
    var bytes = new byte[limit + 1];
    var length = file.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
    if (length > limit) return Fail("SPEC000", "$", "File exceeds 64 KiB");
    var text = new UTF8Encoding(false, true).GetString(bytes, 0, length);
    var root = Node.Parse(text.TrimStart('\uFEFF'));
    object model = args[0] == "fcis" ? Binding.Fcis(root) : Binding.Gate(root);
    Console.WriteLine(JsonSerializer.Serialize(new { status = "pass", profile = args[0], version = 1, model }, json));
    return 0;
}
catch (SpecError e) { return Fail(e.Code, e.Path, e.Message, e.At); }
catch (YamlException e) { return Fail("SPEC001", "$", "Invalid YAML document", e.Start); }
catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
{
    return Fail("SPEC000", "$", "Cannot read UTF-8 input");
}

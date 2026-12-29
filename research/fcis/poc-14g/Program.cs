using System.Text.Json;
using Billing;

var options = new JsonSerializerOptions(JsonSerializerDefaults.Web);
Console.WriteLine(JsonSerializer.Serialize(new
{
    Host = TimeZoneInfo.Local.Id, Interval = Calendar.Interval(), Values = Values.Probe()
}, options));

while (Console.ReadLine() is { } line)
{
    var request = JsonSerializer.Deserialize<Request>(line, options) ?? throw new ArgumentException();
    Console.WriteLine(JsonSerializer.Serialize(Handler.Handle(request), options));
}

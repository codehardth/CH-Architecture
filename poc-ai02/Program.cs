using System.Reflection;
using System.Text.Json;
using Shop.Core;

// Only the boundary reads stdin and serializes. The Core returns data.
var amounts = JsonSerializer.Deserialize<long[]>(Console.In.ReadToEnd())!;
var property = typeof(Quote).GetProperty(nameof(Quote.AmountCents))!;
var type = property.PropertyType;
Console.WriteLine(JsonSerializer.Serialize(new
{
    unit = property.GetCustomAttribute<UnitAttribute>()?.Name,
    type = (Nullable.GetUnderlyingType(type) ?? type).Name,
    nullable = Nullable.GetUnderlyingType(type) is not null,
    rows = amounts.Select(Orders.Decide).ToArray()
}, JsonSerializerOptions.Web));

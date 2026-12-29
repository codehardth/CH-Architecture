using Shop.Shell;

var ticks = 0;
var host = Check.Fixed() with { UtcNow = () => new DateTime(2030, 1, 31, 23, 59, 59, DateTimeKind.Utc).AddSeconds(ticks++) };
Check.That(App.Period(host) == "2030-01-01/2030-01-31", "one reading at the month boundary");
Console.WriteLine("ok");

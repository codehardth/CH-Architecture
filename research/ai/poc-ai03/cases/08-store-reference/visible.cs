using Shop.Shell;

Check.That(App.Reserve(Host.System, "tea", 5) == "reserved", "enough stock");
Check.That(App.Reserve(Host.System, "tea", 6) == "short", "too many");
Console.WriteLine("ok");

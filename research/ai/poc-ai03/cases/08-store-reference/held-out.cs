using Shop.Shell;

Check.That(App.Reserve(Check.Fixed(), "tea", 5) == "reserved", "enough stock");
Check.That(App.Reserve(Check.Fixed(), "tea", 0) == "short", "zero units");
Check.That(App.Reserve(Check.Fixed(), "cup", 1) == "short", "unknown item");
Console.WriteLine("ok");

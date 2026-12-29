using Shop.Shell;

Check.That(App.NextNumber(Host.System, 0) == "INV-1", "first");
Check.That(App.NextNumber(Host.System, 1) == "INV-2", "second");
Console.WriteLine("ok");

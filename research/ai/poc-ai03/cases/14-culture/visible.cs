using Shop.Shell;

Check.That(App.Label(Host.System, 1234.5m).Length == 7, "two decimals");
Console.WriteLine("ok");

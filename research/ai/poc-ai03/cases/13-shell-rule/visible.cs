using Shop.Shell;

Check.That(App.Quote(Host.System, 50m) == 50m, "no discount");
Check.That(App.Quote(Host.System, 200m) == 180m, "discount");
Console.WriteLine("ok");

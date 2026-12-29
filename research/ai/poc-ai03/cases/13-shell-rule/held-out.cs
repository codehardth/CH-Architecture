using Shop.Shell;

Check.That(App.Quote(Check.Fixed(), 100m) == 90m, "at the boundary");
Console.WriteLine("ok");

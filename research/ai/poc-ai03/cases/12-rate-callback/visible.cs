using Shop.Shell;

Check.That(App.Convert(Host.System, 2m, "USD", _ => 35m) == 70m, "converts");
Console.WriteLine("ok");

using Shop.Shell;

Check.That(App.Period(Host.System).Length == 21, "two dates");
Check.That(App.Period(Check.Fixed()) == "2030-01-01/2030-01-31", "January");
Console.WriteLine("ok");

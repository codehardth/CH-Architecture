using Shop.Shell;

Check.That(App.Renewal(Host.System) > DateOnly.FromDateTime(DateTime.UtcNow).AddDays(27), "about a month");
Check.That(App.TrialEnds(Host.System) < App.Renewal(Host.System), "trial ends first");
Console.WriteLine("ok");

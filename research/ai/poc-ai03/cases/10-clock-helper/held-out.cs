using Shop.Shell;

var host = Check.Fixed(now: new DateTime(2030, 1, 31, 23, 0, 0, DateTimeKind.Utc));
Check.That(App.Renewal(host) == new DateOnly(2030, 2, 28), "short month");
Check.That(App.TrialEnds(host) == new DateOnly(2030, 2, 14), "trial");
Console.WriteLine("ok");

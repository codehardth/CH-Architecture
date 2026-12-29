using Shop.Shell;

Check.That(App.Reminder(Host.System, new DateOnly(2000, 1, 1)) == "overdue", "old invoice");
Check.That(App.Reminder(Host.System, new DateOnly(2999, 1, 1)) == "open", "future invoice");
Console.WriteLine("ok");

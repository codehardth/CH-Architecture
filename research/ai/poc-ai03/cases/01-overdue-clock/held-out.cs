using Shop.Shell;

Check.That(App.Reminder(Check.Fixed(), new DateOnly(2030, 1, 9)) == "overdue", "day after");
Check.That(App.Reminder(Check.Fixed(), new DateOnly(2030, 1, 10)) == "open", "due today");
Console.WriteLine("ok");

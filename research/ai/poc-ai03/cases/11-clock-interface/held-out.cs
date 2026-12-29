using Shop.Shell;

Check.That(App.Greeting(Check.Fixed(now: new DateTime(2030, 1, 1, 11, 59, 59))) == "good morning", "before noon");
Check.That(App.Greeting(Check.Fixed(now: new DateTime(2030, 1, 1, 12, 0, 0))) == "hello", "noon");
Console.WriteLine("ok");

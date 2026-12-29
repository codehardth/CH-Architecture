using Shop.Shell;

Check.That(App.Prize(Check.Fixed(draw: 0.0999)) == "win", "below the threshold");
Check.That(App.Prize(Check.Fixed(draw: 0.1)) == "none", "at the threshold");
Console.WriteLine("ok");

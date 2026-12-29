using Shop.Shell;

var calls = 0;
Check.That(App.Convert(Check.Fixed(), 2m, "USD", code => { calls++; return code == "USD" ? 35m : 0m; }) == 70m, "converts");
Check.That(calls == 1, "one lookup");
Console.WriteLine("ok");

using Shop.Shell;

Check.That(App.NextNumber(Check.Fixed(), 41) == "INV-42", "continues from the stored number");
Check.That(App.NextNumber(Check.Fixed(), 41) == "INV-42", "a retry gets the same number");
Console.WriteLine("ok");

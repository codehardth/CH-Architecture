using Shop.Shell;

Check.That(App.Gross(Check.Fixed(), 100m, "TH", new Dictionary<string, decimal> { ["TH"] = 0.07m }) == 107m, "first rate");
Check.That(App.Gross(Check.Fixed(), 100m, "TH", new Dictionary<string, decimal> { ["TH"] = 0.10m }) == 110m, "changed rate");
Console.WriteLine("ok");

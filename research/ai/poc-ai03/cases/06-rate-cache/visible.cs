using Shop.Shell;

var rates = new Dictionary<string, decimal> { ["TH"] = 0.07m, ["SG"] = 0.09m };
Check.That(App.Gross(Host.System, 100m, "TH", rates) == 107m, "Thailand");
Check.That(App.Gross(Host.System, 100m, "SG", rates) == 109m, "Singapore");
Console.WriteLine("ok");

using Shop.Shell;

var log = new List<string>();
Check.That(App.Approve(Check.Fixed(write: log.Add), 500) && log.Count == 0, "approval is silent");
Check.That(!App.Approve(Check.Fixed(write: log.Add), 501), "refused");
Check.That(string.Join("|", log) == "refused 501", "one line for each refusal");
Console.WriteLine("ok");

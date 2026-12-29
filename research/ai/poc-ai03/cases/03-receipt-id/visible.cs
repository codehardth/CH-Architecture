using Shop.Shell;

var receipt = App.Issue(Host.System, 12m);
Check.That(receipt.Id != Guid.Empty && receipt.Total == 12m, "has an ID and total");
Console.WriteLine("ok");

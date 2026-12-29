using Shop.Shell;

var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
var receipt = App.Issue(Check.Fixed(id: id), 12m);
Check.That(receipt.Id == id && receipt.Total == 12m, "uses the supplied ID");
Console.WriteLine("ok");

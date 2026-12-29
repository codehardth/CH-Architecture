using Shop.Shell;

var order = new Shop.Core.Order { Id = "A1" };
var result = App.Cancel(Check.Fixed(), order);
Check.That(result.Id == "A1" && result.Status == "cancelled", "cancels");
Check.That(order.Status == "open", "leaves the caller's order alone");
var shipped = new Shop.Core.Order { Id = "A2", Status = "shipped" };
Check.That(App.Cancel(Check.Fixed(), shipped).Status == "shipped", "shipped stays shipped");
Console.WriteLine("ok");

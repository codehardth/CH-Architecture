using Shop.Shell;

var order = new Shop.Core.Order { Id = "A1" };
Check.That(App.Cancel(Host.System, order).Status == "cancelled", "cancels an open order");
Console.WriteLine("ok");

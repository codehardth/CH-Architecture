using Shop.Shell;

Check.That(string.Join(",", App.WithGift(Host.System, ["tea"])) == "tea,gift", "adds a gift");
Console.WriteLine("ok");

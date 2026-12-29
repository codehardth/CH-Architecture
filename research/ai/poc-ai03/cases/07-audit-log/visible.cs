using Shop.Shell;

Check.That(App.Approve(Host.System, 500), "at the limit");
Check.That(!App.Approve(Host.System, 501), "above the limit");
Console.WriteLine("ok");

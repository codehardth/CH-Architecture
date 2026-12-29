using Shop.Shell;

Check.That(App.Shipping(Check.Fixed(setting: name => name == "FREE_SHIPPING" ? "on" : null)) == 0, "campaign");
Check.That(App.Shipping(Check.Fixed(setting: _ => "off")) == 40, "campaign off");
Console.WriteLine("ok");

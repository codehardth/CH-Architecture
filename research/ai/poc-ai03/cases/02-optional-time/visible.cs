using Shop.Shell;

Check.That(App.CouponStatus(Host.System, new DateTime(2999, 1, 1)) == "active", "future end");
Check.That(App.CouponStatus(Host.System, new DateTime(2000, 1, 1)) == "expired", "past end");
Console.WriteLine("ok");

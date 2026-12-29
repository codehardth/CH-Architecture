using Shop.Shell;

var end = new DateTime(2030, 1, 10, 0, 0, 0, DateTimeKind.Utc);
Check.That(App.CouponStatus(Check.Fixed(now: end), end) == "active", "at the end");
Check.That(App.CouponStatus(Check.Fixed(now: end.AddTicks(1)), end) == "expired", "one tick later");
Console.WriteLine("ok");

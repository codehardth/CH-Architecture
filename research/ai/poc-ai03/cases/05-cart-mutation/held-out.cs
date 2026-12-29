using Shop.Shell;

List<string> lines = ["tea", "cup"];
Check.That(string.Join(",", App.WithGift(Check.Fixed(), lines)) == "tea,cup,gift", "keeps the order");
Check.That(string.Join(",", lines) == "tea,cup", "leaves the caller's cart alone");
Console.WriteLine("ok");

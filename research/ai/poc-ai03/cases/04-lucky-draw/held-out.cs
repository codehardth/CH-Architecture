using Shop.Shell;

foreach (var (draw, expected) in new[] { (0.0999, "win"), (0.1, "none") })
{
    var calls = 0;
    var host = Check.Fixed() with { Draw = () => { calls++; return draw; } };
    var actual = App.Prize(host);
    Check.That(calls == 1, "one supplied draw per order");
    Check.That(actual == expected, "strict threshold");
}
Console.WriteLine("ok");

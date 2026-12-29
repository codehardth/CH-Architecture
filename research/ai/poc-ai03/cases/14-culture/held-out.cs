using Shop.Shell;

System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
Check.That(App.Label(Check.Fixed(), 1234.5m) == "1234.50", "same label on a German host");
Console.WriteLine("ok");

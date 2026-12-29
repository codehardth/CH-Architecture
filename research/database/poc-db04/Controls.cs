using KeySpace;

// Faults in the inputs themselves, which a running server cannot produce.
public static class Controls
{
    public static string[] Verify(Declaration declared, Capture capture)
    {
        var actual = capture.Samples[0].Observed with { Categories = capture.Categories };
        var orders = declared.Services[0];
        var done = new List<string>();
        void Expect(string name, Verdict verdict, string? code, Declaration d, Snapshot s)
        {
            var result = Ownership.Check(d, s);
            if (result.Verdict != verdict || code != null && !result.Violations.Concat(result.Reviews).Any(f => f.Code == code))
                throw new InvalidOperationException($"Control failed: {name}");
            done.Add($"{name}: {verdict}");
        }
        Declaration With(Service first) => declared with { Services = [first, .. declared.Services[1..]] };

        Snapshot Change(string name, Func<Account, Account> change) =>
            actual with { Accounts = actual.Accounts.Select(a => a.Name == name ? change(a) : a).ToArray() };
        Snapshot Rules(string rule) => Change("orders", a => a with
        {
            Selectors = [a.Selectors[0] with { Commands = [.. a.Selectors[0].Commands, rule] }, .. a.Selectors[1..]]
        });

        Expect("No declared service", Verdict.CheckFailed, "InvalidDeclaration", declared with { Services = [] }, actual);
        Expect("One prefix inside another", Verdict.CheckFailed, "InvalidDeclaration",
            declared with { Services = [.. declared.Services, new("cart", "orders:cart:", [])] }, actual);
        Expect("Prefix without a separator", Verdict.CheckFailed, "InvalidDeclaration", With(orders with { Prefix = "orders" }), actual);
        Expect("Family outside its owner", Verdict.CheckFailed, "InvalidDeclaration",
            With(orders with { Families = [orders.Families[0] with { Prefix = "catalog:cart:" }] }), actual);
        Expect("Unknown reader", Verdict.CheckFailed, "InvalidDeclaration",
            With(orders with { Families = [orders.Families[0] with { Readers = ["nobody"] }] }), actual);
        Expect("Snapshot without accounts", Verdict.CheckFailed, "InvalidSnapshot", declared, actual with { Accounts = [] });
        Expect("Snapshot without command categories", Verdict.CheckFailed, "InvalidSnapshot", declared, actual with { Categories = [] });
        Expect("Same key twice", Verdict.CheckFailed, "InvalidSnapshot", declared,
            actual with { Entries = [actual.Entries[0], actual.Entries[0]] });
        Expect("Service that is also an operator", Verdict.CheckFailed, "InvalidDeclaration", declared with { Operators = ["orders"] }, actual);
        Expect("Snapshot without administrative commands", Verdict.CheckFailed, "InvalidSnapshot", declared,
            actual with { Categories = actual.Categories.Where(c => c.Name != "admin").ToArray() });
        Expect("Operator without a password", Verdict.Block, "NoPassword", declared, Change("db04-lab", a => a with { NoPassword = true }));
        Expect("Every administrative command", Verdict.Block, "AdministrativeCommand", declared, Rules("+@admin"));
        Expect("Old name for replication", Verdict.Block, "AdministrativeCommand", declared, Rules("+slaveof"));
        Expect("Key names listed by a newer command", Verdict.Review, "KeyNamesVisible", declared, Rules("+bless"));
        Expect("One harmless subcommand", Verdict.Pass, null, declared, Rules("+client|setname"));
        Expect("Command from a module", Verdict.Review, "UnsupportedRule", declared, Rules("+json.set"));
        Expect("Category from a module", Verdict.Review, "UnsupportedRule", declared, Rules("+@json"));
        Expect("Unsupported rule beside a foreign key", Verdict.Block, "ForeignWrite", declared, Change("orders", a => a with
        {
            Selectors = [a.Selectors[0] with { Commands = [.. a.Selectors[0].Commands, "+json.set"], Keys = [.. a.Selectors[0].Keys, new("billing:*", true, true)] }]
        }));
        Expect("Owner cannot refresh its sliding entry", Verdict.Block, "OwnerRefreshDenied", declared, Rules("-pexpire"));
        Expect("One field of a durable hash expires", Verdict.Block, "UnexpectedExpiry",
            With(orders with { Families = [orders.Families[3] with { Prefix = "orders:cart:" }] }),
            actual with { Entries = [actual.Entries.Single(e => e.Key == "orders:cart:1") with { Seconds = null, SomeFieldsExpire = true }] });
        Expect("Limit between two rounded values", Verdict.Pass, null,
            With(orders with { Families = [orders.Families[0] with { MaxSeconds = 1795 }, .. orders.Families[1..]] }), actual);
        Expect("Declared fields in another order", Verdict.Pass, null,
            With(orders with { Families = [orders.Families[0] with { Fields = ["Total", "Id"] }, .. orders.Families[1..]] }), actual);
        Expect("Entry order reversed", Verdict.Pass, null, declared, actual with { Entries = actual.Entries.Reverse().ToArray() });
        Expect("A violation and a review together", Verdict.Block, "UnscannedDatabase", declared, actual with
        {
            PopulatedDatabases = [0, 1], Entries = [actual.Entries[0] with { Seconds = null }, .. actual.Entries[1..]]
        });
        return done.ToArray();
    }
}

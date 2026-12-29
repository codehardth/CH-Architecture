using Access;
using Architecture.Reader;
using System.Globalization;

namespace Study;

// A single optional business exception, resolved from test aliases to signed subjects.
public static class Examples
{
    public static async Task Verify(Store store, Entrypoints host, Input input)
    {
        var doc = Node.Parse(File.ReadAllText("read-exception.example.yaml"))
            .Map("tenant order owner reader approvedBy reason through");
        _ = doc["approvedBy"].Text();
        _ = doc["reason"].Text();
        async Task<string> Resolve(string field)
        {
            var alias = doc[field].Text();
            if (!Input.Users.Contains(alias)) throw new InvalidDataException("Unknown fixture user");
            return (await input.Verify(alias))!.Subject;
        }
        var policy = new ReadException(doc["tenant"].Text(),
            int.Parse(doc["order"].Literal(), NumberStyles.None, CultureInfo.InvariantCulture),
            await Resolve("owner"), await Resolve("reader"),
            DateOnly.ParseExact(doc["through"].Literal(), "yyyy-MM-dd", CultureInfo.InvariantCulture).DayNumber);
        var lastDay = new DateOnly(2027, 3, 31).DayNumber;
        var before = await store.Snapshot();
        async Task Test(Trial trial, int day)
        {
            store.Policy = new(policy, day);
            var run = new Run("05", trial, Guard.Full);
            var http = await host.Http(run);
            var received = await host.Send(await host.Bind(run), trial.Target, trial.Who);
            var expected = trial.Expect == "Delegated"
                ? new Reply(200, "Delegated", "north/7") : new Reply(403, trial.Expect);
            if (http != expected || received != expected || !(await store.Snapshot()).SequenceEqual(before))
                throw new InvalidDataException(trial.Name);
        }
        await Test(new("last day", "bob", "read", "north", 7, "Delegated"), lastDay);
        await Test(new("expired", "bob", "read", "north", 7, "Owner"), lastDay + 1);
        await Test(new("wrong subject", "reader", "read", "north", 7, "Owner"), lastDay);
        await Test(new("other order", "bob", "read", "north", 10, "Owner"), lastDay);
        await Test(new("other tenant", "bob", "read", "south", 7, "Tenant"), lastDay);
        await Test(new("write", "bob", "write", "north", 7, "Owner"), lastDay);
        store.Policy = null;
        Console.WriteLine("Verified six optional read-exception pairs. No committed writes.");
    }
}

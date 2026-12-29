using System.Security.Claims;
using Access;
using Npgsql;
using Probes;

namespace Study;

// Checks that the case matrix cannot express: tokens Keycloak would not issue, ambiguous claims,
// near misses of the read exception, and changes that overlap an authorization decision.
public static class Controls
{
    private static void Require(bool ok, string name)
    {
        if (!ok) throw new InvalidDataException("Control " + name);
    }

    public static async Task Offline()
    {
        using var forged = new ForgedTokens();
        var jwks = forged.Jwks;
        async Task<string> Outcome(string token)
        {
            try
            {
                return (await new Input(ForgedTokens.Issuer, jwks, new() { ["alice"] = token }).Verify("alice"))!.Subject;
            }
            catch (InvalidDataException e)
            {
                return e.Message;
            }
        }
        (string Name, string Token, string Expected)[] tokens = [
            ("valid", forged.Create("portal"), "control"),
            ("audience", forged.Create("portal", audience: "ch-billing"), "Unexpected token result"),
            ("client", forged.Create("inventory"), "Wrong authorized party"),
            .. forged.Refused("portal").Select(x => (x.Name, x.Token, "Unexpected token result"))
        ];
        foreach (var (name, token, expected) in tokens) Require(await Outcome(token) == expected, "token " + name);

        static Caller? Read(params (string, string)[] claims) =>
            Input.Extract(new ClaimsIdentity(claims.Select(x => new Claim(x.Item1, x.Item2))));
        (string, string)[] signed = [("sub", "a"), ("azp", "portal"), ("permission", "order.read")];
        var order = new Target("north", 7, "read", null);
        Require(Read([.. signed, ("tenant", "north")]) is { Tenant: "north", Read: true, Write: false }, "claims");
        Require(Gate.Denial(Read([.. signed, ("tenant", "north"), ("tenant", "south")]), order, Guard.Full)
            is { Status: 403, Reason: "Tenant" }, "two tenants");
        Require(Read(("azp", "portal")) == null && Read(("sub", "a")) == null &&
            Read([.. signed, ("sub", "b")]) == null && Read([.. signed, ("azp", "inventory")]) == null, "identity");
        Require(Read([.. signed, ("scope", "email dispatch")])!.Dispatch &&
            !Read([.. signed, ("scope", "no-dispatch dispatcher")])!.Dispatch, "scope");

        var reader = new Caller("b", "portal", "north", true, false, false);
        Require(Gate.Denial(reader with { Read = false, Write = true }, order, Guard.Full)?.Reason == "Permission", "write only");
        Require(Gate.Denial(reader with { Tenant = "" }, order with { Tenant = "" }, Guard.Full)?.Reason == "Tenant", "blank tenant");
        var row = new Resource("north", 7, "a");
        var rule = new ReadException("north", 7, "a", "b", 10);
        string Shared(Caller who, Resource stored, ReadException allowed) => Gate.Check(who,
            order with { Tenant = stored.Tenant, Id = stored.Id }, stored, Guard.Full, new(allowed, 10)).Reason;
        Require(Shared(reader, row, rule) == "Delegated", "exception");
        Require(Shared(reader, row with { Owner = "c" }, rule) == "Owner", "exception after a transfer");
        Require(Shared(reader, row with { Id = 8 }, rule) == "Owner", "exception for another order of the same owner");
        Require(Shared(reader with { Tenant = "south" }, row with { Tenant = "south" }, rule) == "Owner", "exception in another tenant");
        Require(Shared(reader with { Read = false }, row, rule) == "Permission", "exception without permission");
        Console.WriteLine($"Verified {tokens.Length} token controls, 4 claim controls and 7 rule controls.");
    }

    public static async Task Races(NpgsqlDataSource db, Store store, Entrypoints host, Input input)
    {
        var before = await store.Snapshot();
        var original = (await input.Verify("alice"))!.Subject;
        var heir = (await input.Verify("bob"))!.Subject;
        foreach (var action in new[] { "read", "write" })
        foreach (var queued in new[] { false, true })
        {
            var run = new Run("05", new("transfer", "alice", action, "north", 7, "Owner"), Guard.Full);
            await using var connection = await db.OpenConnectionAsync();
            await using var tx = await connection.BeginTransactionAsync();
            const string assign = "update orders set owner_id=$1 where tenant='north' and id=7";
            await using var transfer = new NpgsqlCommand(assign, connection, tx);
            transfer.Parameters.AddWithValue(heir);
            await transfer.ExecuteNonQueryAsync();
            // The request starts while the transfer is uncommitted, so its decision must wait for it.
            var pending = queued ? host.Send(await host.Bind(run), run.Trial.Target, "alice") : host.Http(run);
            while (!pending.IsCompleted && !await Blocked(db)) await Task.Delay(20);
            await tx.CommitAsync();
            Require(await pending == new Reply(403, "Owner"), $"{action} during a transfer");
            await using var restore = db.CreateCommand(assign);
            restore.Parameters.AddWithValue(original);
            await restore.ExecuteNonQueryAsync();
        }
        Require((await store.Snapshot()).SequenceEqual(before), "transfer effect");

        var service = new Run("07", new("shared ticket", "inventory", "write", "north", 9, "Allowed"), Guard.Full);
        var ticket = await host.Bind(service);
        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.Apply(service.Trial.Target, null, ticket)));
        var changed = before.Zip(await store.Snapshot()).Where(x => x.First != x.Second).ToArray();
        Require(replies.Count(x => x.Status == 200) == 1 && replies.Count(x => x == new Reply(401, "Unbound")) == 7 &&
            changed is [{ First: var a, Second: var b }] && b == new Row("north", 9, a.Version + 1), "concurrent ticket");
        Console.WriteLine("Verified four requests during an ownership transfer and eight concurrent uses of one ticket.");
    }

    private static async Task<bool> Blocked(NpgsqlDataSource db)
    {
        await using var cmd = db.CreateCommand("""
            select exists(select 1 from pg_stat_activity
            where application_name = current_setting('application_name') and wait_event_type = 'Lock')
            """);
        return (bool)(await cmd.ExecuteScalarAsync())!;
    }
}

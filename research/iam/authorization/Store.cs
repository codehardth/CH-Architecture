using System.Text.Json;
using Access;
using Npgsql;

namespace Study;

public sealed record Binding(Caller? Caller, Target Target, Guard Guard);
public sealed record Reply(int Status, string Reason, string? Payload = null);
public sealed record Dispatch(Guid Ticket, Target Target, string ClaimedOwner, string ClaimedClient);
public sealed record Row(string Tenant, int Id, int Version);

public sealed class Store(NpgsqlDataSource db)
{
    // The sequential driver changes the policy only between completed observations.
    public Approval? Policy { get; set; }

    public async Task Seed(Input input)
    {
        await using var cmd = db.CreateCommand("""
            create table orders(tenant text, id int, owner_id text not null, payload text not null,
                                version int not null default 0, primary key(tenant,id));
            create table tickets(id uuid primary key, binding text not null);
            """);
        await cmd.ExecuteNonQueryAsync();
        var owners = new Dictionary<string, string>();
        foreach (var name in Input.Users) owners.Add(name, (await input.Verify(name))!.Subject);
        if (owners.Values.Distinct().Count() != owners.Count) throw new InvalidDataException("Subject collision");
        owners.Add("inventory", "service:inventory");
        (string Region, int Id, string Owner)[] rows = [
            ("north",7,"alice"), ("north",8,"bob"), ("north",9,"inventory"), ("north",10,"reader"),
            ("north",11,"unassigned"), ("south",7,"alice"), ("south",8,"cara"), ("south",9,"inventory")
        ];
        foreach (var (region, id, owner) in rows)
        {
            await using var insert = db.CreateCommand("insert into orders(tenant,id,owner_id,payload) values ($1,$2,$3,$4)");
            insert.Parameters.AddWithValue(region);
            insert.Parameters.AddWithValue(id);
            insert.Parameters.AddWithValue(owners[owner]);
            insert.Parameters.AddWithValue($"{region}/{id}");
            await insert.ExecuteNonQueryAsync();
        }
    }

    public async Task<Row[]> Snapshot()
    {
        await using var cmd = db.CreateCommand("select tenant,id,version from orders order by tenant collate \"C\",id");
        await using var reader = await cmd.ExecuteReaderAsync();
        var rows = new List<Row>();
        while (await reader.ReadAsync()) rows.Add(new(reader.GetString(0), reader.GetInt32(1), reader.GetInt32(2)));
        return rows.ToArray();
    }

    public async Task<Guid> Bind(Binding value)
    {
        var id = Guid.NewGuid();
        await using var cmd = db.CreateCommand("insert into tickets values ($1,$2)");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(JsonSerializer.Serialize(value));
        await cmd.ExecuteNonQueryAsync();
        return id;
    }

    // Authorization metadata is locked until the payload read or mutation commits.
    // A broker delivery consumes the trusted context in that same transaction.
    public async Task<Reply> Apply(Target target, Binding? http, Guid? ticket)
    {
        await using var connection = await db.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        var binding = http;
        if (ticket.HasValue)
        {
            await using var take = new NpgsqlCommand("delete from tickets where id=$1 returning binding", connection, tx);
            take.Parameters.AddWithValue(ticket.Value);
            if (await take.ExecuteScalarAsync() is string json) binding = JsonSerializer.Deserialize<Binding>(json);
        }
        if (binding == null || binding.Target != target)
        {
            await tx.CommitAsync();
            return new(401, "Unbound");
        }
        var denial = Gate.Denial(binding.Caller, target, binding.Guard);
        if (denial != null)
        {
            await tx.CommitAsync();
            return new(denial.Status, denial.Reason);
        }
        NpgsqlCommand Query(string sql)
        {
            var cmd = new NpgsqlCommand(sql, connection, tx);
            cmd.Parameters.AddWithValue(target.Tenant);
            cmd.Parameters.AddWithValue(target.Id);
            return cmd;
        }
        await using var metadata = Query("select owner_id from orders where tenant=$1 and id=$2 for update");
        var owner = (string?)await metadata.ExecuteScalarAsync();
        Resource? row = owner == null ? null : new(target.Tenant, target.Id, owner);
        var decision = Gate.Check(binding.Caller, target, row, binding.Guard, Policy);
        string? payload = null;
        if (decision.Status == 200)
        {
            await using var effect = Query(target.Action == "read"
                ? "select payload from orders where tenant=$1 and id=$2"
                : "update orders set version=version+1 where tenant=$1 and id=$2 returning payload");
            payload = (string?)await effect.ExecuteScalarAsync();
        }
        await tx.CommitAsync();
        return new(decision.Status, decision.Reason, payload);
    }
}

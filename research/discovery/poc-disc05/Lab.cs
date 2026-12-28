using Adapters;
using Npgsql;
using RabbitMQ.Client;
using System.Threading.Channels;

namespace Shop;

public static class Lab
{
    public static async Task<Observation[]> Run()
    {
        var pg = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("DISC05_PG") ?? "");
        if (pg.Host != "127.0.0.1") throw new ArgumentException("Use disposable loopback PostgreSQL");
        var samples = new List<Observation>();
        using var broker = new Broker();
        foreach (var engine in new[] { Engine.Wolverine, Engine.MassTransit })
        foreach (var trial in engine == Engine.Wolverine ? Trial.Common.Concat(Trial.WolverineOnly) : Trial.Common)
        {
            Console.WriteLine($"Probing {engine} / {trial.Name}");
            samples.Add(await broker.Isolate((scope, uri, channel) =>
                RunOne(engine, trial, broker, scope, uri, channel, pg.ConnectionString)));
        }
        await broker.Isolate(async (_, uri, _) =>
        {
            await WolverineApp.RejectOtherRoutes(uri);
            return true;
        });
        return samples.ToArray();
    }

    private static async Task<Observation> RunOne(Engine engine, Trial trial, Broker broker,
        string scope, Uri uri, IChannel channel, string database)
    {
        var arrivals = Channel.CreateUnbounded<Arrival>();
        var body = new OrderPlaced(Guid.NewGuid());
        var schema = "inbox_" + Guid.NewGuid().ToString("N");
        await using var db = NpgsqlDataSource.Create(database);
        var persistent = trial.UsesDatabase;
        if (persistent) await db.CreateCommand($"CREATE SCHEMA {schema}").ExecuteNonQueryAsync();
        try
        {
            Observation sample;
            await using (IApplication app = engine == Engine.Wolverine ? new WolverineApp() : new MassTransitApp())
            {
                if (app is WolverineApp w)
                    await w.Start(trial, uri, arrivals.Writer, database, schema);
                else await ((MassTransitApp)app).Start(trial, uri, arrivals.Writer);

                var routes = app.Routes().OrderBy(x => x.Contract, StringComparer.Ordinal).ToArray();
                var listeners = app.Listeners().OrderBy(x => x.Queue, StringComparer.Ordinal).ToArray();
                var exchange = routes.Single(x => x.Contract == typeof(OrderPlaced).FullName).Exchange;
                var before = await broker.Destinations(scope, exchange, "");
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
                var token = timeout.Token;
                var (publication, key) = await Broker.Witness(channel, exchange, body, app, token);
                var copies = new List<Arrival>();
                for (var n = 0; n < (trial.Fanout ? 2 : 1); n++)
                    copies.Add(await arrivals.Reader.ReadAsync(token));
                if (copies.Any(x => x.Probe != body.Id || x.Source != app.SenderIdentity) || copies.Select(x => x.Message).Distinct().Count() != 1)
                    throw new InvalidDataException("Wrong message or publication identity");

                bool? persisted = null;
                if (trial.Mode == Processing.Durable)
                {
                    await using var cmd = db.CreateCommand(
                        $"SELECT count(*) FROM {schema}.wolverine_incoming_envelopes WHERE id=@id AND status='Handled'");
                    cmd.Parameters.AddWithValue("id", copies.Single().Message);
                    while ((long)(await cmd.ExecuteScalarAsync(token))! != 1) await Task.Delay(25, token);
                    persisted = true;
                }
                var after = await broker.Destinations(scope, publication.Exchange, key);
                if (!before.SequenceEqual(after)) throw new InvalidDataException("Broker destinations changed");
                sample = new(trial.Name, engine, app.Publisher, routes, listeners, publication, key, after,
                    copies.Select(x => x.Receipt).OrderBy(x => x.Queue, StringComparer.Ordinal).ToArray(), persisted);
            }
            if (arrivals.Reader.TryPeek(out _)) throw new InvalidDataException("Extra receipt");
            if (persistent && trial.Mode != Processing.Durable)
            {
                // The host has stopped, so a missing row can no longer be a late one.
                await using var rows = db.CreateCommand($"SELECT count(*) FROM {schema}.wolverine_incoming_envelopes");
                sample = sample with { InboxRow = (long)(await rows.ExecuteScalarAsync())! != 0 };
            }
            return sample;
        }
        finally
        {
            if (persistent) await db.CreateCommand($"DROP SCHEMA {schema} CASCADE").ExecuteNonQueryAsync();
        }
    }
}

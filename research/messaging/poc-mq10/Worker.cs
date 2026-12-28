using JasperFx.Resources;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Npgsql;
using Wolverine;
using Wolverine.Postgresql;
using Wolverine.RabbitMQ;

public sealed class ReservationHandler
{
    public static Task Handle(Reserve message, Envelope envelope, Worker worker) => worker.Apply(message, envelope);
}

public sealed class Worker(NpgsqlDataSource db, Scenario[] cases, string schema, bool park)
{
    public static IHost Build(Settings settings, NpgsqlDataSource db, Scenario[] cases, bool park)
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.SetMinimumLevel(LogLevel.Warning);
        builder.Services.AddSingleton(new Worker(db, cases, settings.Schema, park));
        builder.Services.AddResourceSetupOnStartup();
        builder.UseWolverine(o =>
        {
            o.CodeGeneration.TypeLoadMode = JasperFx.CodeGeneration.TypeLoadMode.Dynamic;
            o.Discovery.DisableConventionalDiscovery().IncludeType<ReservationHandler>();
            o.PersistMessagesWithPostgresql(settings.Scoped, settings.Schema);
            o.Durability.Mode = DurabilityMode.Solo;
            o.Durability.KeepAfterMessageHandling = TimeSpan.FromMinutes(10);
            o.Durability.ScheduledJobFirstExecution = TimeSpan.FromSeconds(1);
            o.Durability.ScheduledJobPollingTime = TimeSpan.FromSeconds(1);
            o.UseRabbitMq(settings.Amqp).AutoProvision().DisableDeadLetterQueueing();
            foreach (var test in cases)
            {
                var listener = o.ListenToRabbitQueue(test.Queue(settings.Schema))
                    .DefaultIncomingMessage<Reserve>().PreFetchCount(1);
                switch (test.Listener)
                {
                    case Listener.Inline: listener.ProcessInline(); break;
                    case Listener.Buffered: listener.BufferedInMemory().MaximumParallelMessages(1); break;
                    case Listener.Durable: listener.UseDurableInbox().MaximumParallelMessages(1); break;
                }
            }
        });
        return builder.Build();
    }

    // Independent, committed instrumentation. This marker never decides whether to apply an effect.
    private async Task Mark(int slot, Guid id, string stage)
    {
        await using var cmd = db.CreateCommand("insert into journal values ($1, $2, $3)");
        cmd.Parameters.AddWithValue(slot);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(stage);
        await cmd.ExecuteNonQueryAsync();
        if (stage == "parked") await Task.Delay(Timeout.InfiniteTimeSpan);
    }

    public async Task Apply(Reserve message, Envelope envelope)
    {
        var test = cases.Single(c => c.Slot == message.Slot);
        var id = envelope.Id;
        if (envelope.Destination?.AbsolutePath.TrimStart('/') != test.Queue(schema))
            throw new InvalidDataException("Wrong queue");
        var delivery = Enum.GetValues<Delivery>().Single(d => test.Id(d) == id);
        if (test.Body(delivery) != message || (park && delivery != Delivery.Original))
            throw new InvalidOperationException("Unexpected envelope or payload");
        await using var connection = await db.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        var apply = true;
        if (test.Guard != Guard.None)
        {
            var key = test.Guard == Guard.Envelope ? id.ToString() : $"reserve/{message.Order}";
            await using var claim = new NpgsqlCommand(
                "insert into claims values ($1, $2, $3) on conflict do nothing", connection, tx);
            claim.Parameters.AddWithValue(message.Slot);
            claim.Parameters.AddWithValue(key);
            claim.Parameters.AddWithValue(message.Order);
            apply = await claim.ExecuteNonQueryAsync() == 1;
        }
        if (park && test.Boundary == Boundary.ClaimOnly)
        {
            // Broken control. A committed claim survives even though no reservation exists.
            await tx.CommitAsync();
            await Mark(test.Slot, id, "parked");
            return;
        }

        if (apply)
        {
            await using var insert = new NpgsqlCommand("insert into effects values ($1, $2, $3, $4)", connection, tx);
            insert.Parameters.AddWithValue(test.Slot);
            insert.Parameters.AddWithValue(message.Order);
            insert.Parameters.AddWithValue(message.Units);
            insert.Parameters.AddWithValue(id);
            await insert.ExecuteNonQueryAsync();
        }
        if (park && test.Boundary == Boundary.BeforeCommit) await Mark(test.Slot, id, "parked");
        await tx.CommitAsync();
        await Mark(test.Slot, id, park ? "parked" : "finished");
    }
}

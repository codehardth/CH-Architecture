using Npgsql;
using RabbitMQ.Client;
using System.Diagnostics;
using System.Text.RegularExpressions;

public sealed record Settings(string Pg, Uri Amqp, int Port, string Schema, string Container)
{
    public string Scoped => new NpgsqlConnectionStringBuilder(Pg) { SearchPath = Schema }.ToString();
    public ConnectionFactory Factory => new() { Uri = Amqp, AutomaticRecoveryEnabled = false,
        RequestedConnectionTimeout = TimeSpan.FromSeconds(5) };

    public static Settings Load(string schema)
    {
        static string Required(string key) => Environment.GetEnvironmentVariable(key) is { Length: > 0 } value
            ? value : throw new InvalidOperationException($"Set {key} for a disposable lab");
        var pg = Required("MQ10_PG");
        var amqp = new Uri(Required("MQ10_AMQP"));
        var ctl = Required("MQ10_RABBIT_CONTAINER");
        if (!Regex.IsMatch(schema, @"\Amq10_[0-9a-f]{32}\z") || amqp.Host != "127.0.0.1" ||
            new NpgsqlConnectionStringBuilder(pg).Host != "127.0.0.1" ||
            !(Regex.IsMatch(ctl, @"\A[0-9a-f]{64}\z") ||
              ctl == "native-mq10" && Required("RABBITMQ_NODENAME") == "mq10@localhost"))
            throw new ArgumentException("Use the isolated loopback lab");
        return new(pg, amqp, int.Parse(Required("MQ10_MANAGEMENT_PORT")), schema, ctl);
    }

    // Pin control to the disposable container or explicitly named native fixture.
    public async Task<string> Control(params string[] args)
    {
        var native = Container == "native-mq10";
        var start = new ProcessStartInfo(native ? "rabbitmqctl" : "docker")
        {
            UseShellExecute = false, RedirectStandardOutput = true
        };
        string[] prefix = native ? ["-n", "mq10@localhost"] : ["exec", Container, "rabbitmqctl"];
        foreach (var arg in prefix.Append("-q").Concat(args)) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(60));
        if (process.ExitCode != 0) throw new InvalidOperationException($"Broker control failed {await output}");
        return await output;
    }
}

using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using Architecture.Policy;

namespace Architecture.Plugins;

internal static class Transport
{
    private static void Stop(Process child)
    {
        try { if (!child.HasExited) child.Kill(entireProcessTree: true); }
        catch (Exception e) when (e is InvalidOperationException or Win32Exception) { }
    }

    private static async Task<byte[]> Read(Process child, Stream stream, int limit, CancellationToken token)
    {
        using var output = new MemoryStream();
        byte[] buffer = new byte[8192];
        int count;
        while ((count = await stream.ReadAsync(buffer, token)) > 0)
        {
            if (output.Length + count > limit)
            {
                Stop(child);
                throw new Rejected("output-limit");
            }
            output.Write(buffer, 0, count);
        }
        return output.ToArray();
    }

    private static async Task<Response> Send(Plugin plugin, Request request, TimeSpan timeout, int outputLimit)
    {
        var info = new ProcessStartInfo(plugin.Executable)
        {
            // Resolve the built-in adapters from the checkout that contains this build.
            WorkingDirectory = plugin.WorkingDirectory ?? Path.GetFullPath("../../../../", AppContext.BaseDirectory),
            UseShellExecute = false, RedirectStandardInput = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in plugin.Arguments) info.ArgumentList.Add(argument);
        using var child = Process.Start(info) ?? throw new Rejected("start");
        using var deadline = new CancellationTokenSource(timeout);
        var token = deadline.Token;
        try
        {
            var output = Read(child, child.StandardOutput.BaseStream, outputLimit, token);
            var errors = Read(child, child.StandardError.BaseStream, 64 * 1024, token);
            await child.StandardInput.BaseStream.WriteAsync(request.Encode(), token);
            child.StandardInput.Close();
            await Task.WhenAll(output, errors, child.WaitForExitAsync(token)).WaitAsync(token);
            return new(await output, child.ExitCode);
        }
        finally { Stop(child); }
    }

    public static async Task<Result> Run(Job job, string hash, TimeSpan? limit = null)
    {
        Result Failure(string reason) => new(new Check(job.Slot, "check-failed", 2),
            job.Plugin.Id, [], null, reason);
        try
        {
            var hello = Request.Create(job, hash, "describe");
            Protocol.Describe(job, hello, await Send(job.Plugin, hello, limit ?? TimeSpan.FromSeconds(15), job.OutputLimit));
            var check = Request.Create(job, hash, "check");
            return Protocol.Accept(job, check, await Send(job.Plugin, check, limit ?? TimeSpan.FromSeconds(270), job.OutputLimit));
        }
        catch (Rejected e) { return Failure(e.Message); }
        catch (OperationCanceledException) { return Failure("timeout"); }
        catch (Win32Exception) { return Failure("start"); }
        catch (IOException) { return Failure("io"); }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException)
        {
            return Failure("invalid-response");
        }
    }
}

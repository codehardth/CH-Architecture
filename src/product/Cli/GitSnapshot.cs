using System.Diagnostics;
using System.Text;

namespace ChArch;

// Read the committed blobs directly. No checkout hooks, export-ignore, smudge filters,
// index writes or changes to the caller's worktree. Never resolve a PR-supplied ref name.
internal static class GitSnapshot
{
    private static Problem Invalid(string reason) => new("GATE001", reason);
    private static bool FullId(string id) => id.Length is 40 or 64 && id.All(char.IsAsciiHexDigit);

    private static (Process Process, Task<string> Error) Start(params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = new UTF8Encoding(false, true),
            ArgumentList = { "--no-replace-objects" }
        };
        info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["LC_ALL"] = "C";
        foreach (var argument in args) info.ArgumentList.Add(argument);
        var process = Process.Start(info) ?? throw Invalid("Cannot start Git.");
        return (process, FirstLine(process.StandardError));
    }

    // Drain the stream, keeping one bounded line without control characters.
    private static async Task<string> FirstLine(StreamReader reader)
    {
        var first = "";
        while (await reader.ReadLineAsync() is { } line)
            if (first == "") first = string.Concat(line.Where(c => !char.IsControl(c))).Trim();
        return first.Length > 300 ? first[..300] + "…" : first;
    }

    private static async Task<(int Exit, string Output, string Error)> Try(params string[] args)
    {
        var (git, error) = Start(args);
        using (git)
        {
            git.StandardInput.Close();
            var output = await git.StandardOutput.ReadToEndAsync();
            await git.WaitForExitAsync();
            return (git.ExitCode, output, await error);
        }
    }

    private static async Task<string> Read(params string[] args)
    {
        var (exit, output, error) = await Try(args);
        if (exit != 0) throw Invalid($"Git {args[0]} failed. {(error == "" ? $"Exit code {exit}." : error)}");
        return output;
    }

    private const string History = "Fetch the full history first, for example with fetch-depth: 0 in actions/checkout or git fetch --unshallow.";

    public static async Task<(string Base, string Requested, string Head)> Resolve(string basis, string? head)
    {
        if (!FullId(basis) || head != null && !FullId(head))
            throw Invalid("Supply full Git commit IDs for --base and --head. Omit --head to use HEAD.");
        if ((await Read("rev-parse", "--show-prefix")).TrimEnd('\r', '\n') != "")
            throw Invalid("Run gate at the repository root.");
        head ??= (await Read("rev-parse", "--verify", "HEAD")).TrimEnd();
        foreach (var id in new[] { basis, head })
        {
            if (!FullId(id)) throw Invalid($"Expected a full commit ID, got {id}.");
            var (exit, type, error) = await Try("cat-file", "-t", id);
            if (exit != 0) throw Invalid($"Commit {id} is not available. {History} Git said: {error}");
            if (type.TrimEnd() != "commit" ||
                !(await Read("rev-parse", "--verify", id + "^{commit}")).TrimEnd().Equals(id, StringComparison.OrdinalIgnoreCase))
                throw Invalid($"Expected a full commit ID, got {id}.");
        }
        // Compare from where the branch started. Later work on the base branch is not a change of this branch.
        var (found, common, reason) = await Try("merge-base", basis, head);
        if (found != 0 || !FullId(common.TrimEnd()))
            throw Invalid($"No common commit of {basis} and {head}. {History}{(reason == "" ? "" : " Git said: " + reason)}");
        return (common.TrimEnd().ToLowerInvariant(), basis.ToLowerInvariant(), head.ToLowerInvariant());
    }

    // --batch replies with "<id> blob <size> LF", the exact bytes, and one LF.
    private static long Size(Stream output, string id)
    {
        var header = new StringBuilder();
        while (header.Length < 100)
        {
            int b = output.ReadByte();
            if (b == '\n') break;
            if (b < 0 || b > 127) throw Invalid("Incomplete Git object header.");
            header.Append((char)b);
        }
        if (header.ToString().Split(' ') is not [var hash, "blob", var length] || hash != id ||
            !long.TryParse(length, out var size) || size < 0) throw Invalid($"Missing or invalid Git blob {id}.");
        return size;
    }

    internal sealed record Entry(string Mode, string Blob);

    internal static bool ValidPath(string? name) =>
        !string.IsNullOrEmpty(name) && !Path.IsPathRooted(name) &&
        !name.Any(c => c is '\\' or ':' || char.IsControl(c)) &&
        name.Split('/').All(p => p is not ("" or "." or "..") && !p.Equals(".git", StringComparison.OrdinalIgnoreCase));

    public static async Task<Dictionary<string, Entry>> Extract(string commit, string destination)
    {
        var files = new Dictionary<string, Entry>(StringComparer.Ordinal);
        var tree = await Read("ls-tree", "--full-tree", "-r", "-z", commit);
        Directory.CreateDirectory(destination);
        var (git, error) = Start("cat-file", "--batch");
        using var _ = git;
        using var output = new BufferedStream(git.StandardOutput.BaseStream);
        var buffer = new byte[81920];
        try
        {
            foreach (var row in tree.Split('\0', StringSplitOptions.RemoveEmptyEntries))
            {
                var parts = row.Split('\t', 2);
                if (parts.Length != 2 || parts[0].Split(' ') is not [var mode, "blob", var id] ||
                    mode is not ("100644" or "100755") || !FullId(id))
                    throw Invalid("Gate requires regular Git files. Symlinks and submodules are unsupported.");
                var name = parts[1];
                if (!ValidPath(name)) throw Invalid("Unsupported path in Git tree.");
                files.Add(name, new(mode, id));
                var path = Path.Combine(destination, name);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                git.StandardInput.Write(id + "\n");
                git.StandardInput.Flush();
                using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
                for (var left = Size(output, id); left > 0;)
                {
                    int count = output.Read(buffer, 0, (int)Math.Min(left, buffer.Length));
                    if (count == 0) throw Invalid($"Incomplete Git blob {id}.");
                    file.Write(buffer, 0, count);
                    left -= count;
                }
                if (output.ReadByte() != '\n') throw Invalid($"Invalid Git blob response for {id}.");
                if (mode == "100755" && !OperatingSystem.IsWindows())
                    File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
            }
            git.StandardInput.Close();
            await git.WaitForExitAsync();
            if (git.ExitCode != 0) throw Invalid($"Could not read the full Git tree. {await error}");
        }
        finally { if (!git.HasExited) git.Kill(entireProcessTree: true); }
        return files;
    }
}

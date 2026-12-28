using System.Diagnostics;
using System.Text;

namespace ChArch;

// Read the committed blobs directly. No checkout hooks, export-ignore, smudge filters,
// index writes or changes to the caller's worktree. Never resolve a PR-supplied ref name.
internal static class GitSnapshot
{
    private static Problem Invalid(string reason) => new("GATE001", reason);
    private static bool FullId(string id) => id.Length is 40 or 64 && id.All(char.IsAsciiHexDigit);

    private static Process Start(params string[] args)
    {
        var info = new ProcessStartInfo("git")
        {
            UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true,
            RedirectStandardError = true, StandardOutputEncoding = new UTF8Encoding(false, true),
            ArgumentList = { "--no-replace-objects" }
        };
        info.Environment["GIT_NO_LAZY_FETCH"] = "1";
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var argument in args) info.ArgumentList.Add(argument);
        var process = Process.Start(info) ?? throw Invalid("Cannot start Git.");
        process.BeginErrorReadLine();
        return process;
    }

    private static async Task<string> Read(params string[] args)
    {
        using var git = Start(args);
        git.StandardInput.Close();
        var output = await git.StandardOutput.ReadToEndAsync();
        await git.WaitForExitAsync();
        if (git.ExitCode != 0) throw Invalid($"Git {args[0]} failed. Run at the repository root with both commits available locally.");
        return output;
    }

    public static async Task<(string Base, string Head)> Resolve(string basis, string? head)
    {
        if (!FullId(basis) || head != null && !FullId(head))
            throw Invalid("Supply full Git commit IDs for --base and --head. Omit --head to use HEAD.");
        if ((await Read("rev-parse", "--show-prefix")).TrimEnd('\r', '\n') != "")
            throw Invalid("Run gate at the repository root.");
        head ??= (await Read("rev-parse", "--verify", "HEAD")).TrimEnd();
        foreach (var id in new[] { basis, head })
            if (!FullId(id) || (await Read("cat-file", "-t", id)).TrimEnd() != "commit" ||
                !(await Read("rev-parse", "--verify", id + "^{commit}")).TrimEnd().Equals(id, StringComparison.OrdinalIgnoreCase))
                throw Invalid($"Expected a full commit ID, got {id}.");
        return (basis.ToLowerInvariant(), head.ToLowerInvariant());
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

    public static async Task Extract(string commit, string destination)
    {
        var tree = await Read("ls-tree", "--full-tree", "-r", "-z", commit);
        Directory.CreateDirectory(destination);
        using var git = Start("cat-file", "--batch");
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
                if (Path.IsPathRooted(name) || name.Any(c => c is '\\' or ':' || char.IsControl(c)) ||
                    name.Split('/').Any(p => p is "" or "." or ".." || p.Equals(".git", StringComparison.OrdinalIgnoreCase)))
                    throw Invalid("Unsupported path in Git tree.");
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
            if (git.ExitCode != 0) throw Invalid("Could not read the full Git tree.");
        }
        finally { if (!git.HasExited) git.Kill(entireProcessTree: true); }
    }
}

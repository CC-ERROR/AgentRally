using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace AgentRally.Core;

// The published, single-file CLI doubles as a stable per-profile launcher when
// installed under this name. Only forward to an identical, locked CLI binary.
public static class SkillLauncher
{
    public static string Name => OperatingSystem.IsWindows() ? "agent-rally.exe" : "agent-rally";
    public static string CliFileName => OperatingSystem.IsWindows() ? "agent-rally-cli.exe" : "agent-rally-cli";
    static StringComparison PathComparison => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
    public static string Folder => Path.Combine(History.Root, "bin");
    public static string Entry => Path.Combine(Folder, Name);
    public static string Registration => Path.Combine(History.Root, "installation.json");
    const string Repair = "Open AgentRally from the trusted package and rescan skills.";
    private sealed record Installation(string CliPath, string Version);

    static string Digest(Stream stream) => Convert.ToHexString(SHA256.HashData(stream));

    static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Unexpected link in AgentRally installation.");
    }

    static FileStream OpenCli(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) ||
            !string.Equals(Path.GetFileName(path), CliFileName, PathComparison) ||
            !File.Exists(path))
            throw new IOException($"Missing {CliFileName}. " + Repair);
        RejectLink(path);
        return File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    }

    static void Replace(string path, Action<Stream> write, bool executable = false)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                write(output);
            if (executable && !OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(temp,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            }
            File.Move(temp, path, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }

    public static void Register(string cli, string expectedHash)
    {
        using var activity = ActivityGuard.Enter(false);
        using var source = OpenCli(cli);
        if (!string.Equals(Digest(source), expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("CLI does not match AgentRally. Extract both files from the same package.");
        Directory.CreateDirectory(History.Root);
        RejectLink(History.Root);
        Directory.CreateDirectory(Folder);
        RejectLink(Folder);
        bool refresh = true;
        if (File.Exists(Entry))
        {
            RejectLink(Entry);
            using var existing = File.OpenRead(Entry);
            refresh = !string.Equals(Digest(existing), expectedHash, StringComparison.OrdinalIgnoreCase);
        }
        if (refresh)
        {
            source.Position = 0;
            Replace(Entry, stream => source.CopyTo(stream), executable: true);
        }
        var data = JsonSerializer.SerializeToUtf8Bytes(new Installation(cli, typeof(SkillLauncher).Assembly.GetName().Version!.ToString()));
        if (File.Exists(Registration))
        {
            RejectLink(Registration);
            if (File.ReadAllBytes(Registration).AsSpan().SequenceEqual(data)) return;
        }
        Replace(Registration, stream => stream.Write(data));
    }

    public static void CheckOwner(string cli, string? expectedHash)
    {
        if (!File.Exists(Registration) && !File.Exists(Entry)) return;
        RejectLink(History.Root);
        RejectLink(Registration);
        var owner = JsonSerializer.Deserialize<Installation>(File.ReadAllText(Registration));
        if (expectedHash == null || !string.Equals(owner?.CliPath, cli, PathComparison))
            throw new IOException($"Launcher belongs to another installation. Check {Registration}");
        if (!File.Exists(Entry)) return;
        RejectLink(Folder);
        RejectLink(Entry);
        using var file = File.OpenRead(Entry);
        if (!string.Equals(Digest(file), expectedHash, StringComparison.OrdinalIgnoreCase))
            throw new IOException($"Launcher changed. Check {Entry}");
    }

    public static void Unregister(string cli, string? expectedHash)
    {
        CheckOwner(cli, expectedHash);
        if (!File.Exists(Registration)) return;
        if (File.Exists(Entry)) File.Delete(Entry);
        File.Delete(Registration);
    }

    public static int Forward(string[] args)
    {
        var self = Environment.ProcessPath!;
        if (!string.Equals(self, Entry, PathComparison) || !File.Exists(Registration))
            throw new IOException("Missing AgentRally registration. " + Repair);
        RejectLink(Registration);
        var registration = JsonSerializer.Deserialize<Installation>(File.ReadAllText(Registration));
        if (registration == null) throw new InvalidDataException(Repair);
        using var target = OpenCli(registration.CliPath);
        using var launcher = File.OpenRead(self);
        if (target.Length != launcher.Length || Digest(target) != Digest(launcher))
            throw new InvalidDataException("AgentRally CLI changed. " + Repair);
        var info = new ProcessStartInfo(registration.CliPath) { UseShellExecute = false };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException(Repair);
        // The console also delivers Ctrl+C to the child. Let it persist the final state.
        static void KeepWaiting(object? sender, ConsoleCancelEventArgs e) => e.Cancel = true;
        Console.CancelKeyPress += KeepWaiting;
        try { process.WaitForExit(); return process.ExitCode; }
        finally { Console.CancelKeyPress -= KeepWaiting; }
    }
}

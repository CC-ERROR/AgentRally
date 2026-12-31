using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace AgentRally.Core;

// Coordinates active ask tasks against cleanup across processes.
// On Windows, named EventWaitHandles auto-close on crash.
// On macOS/Linux, user- and home-scoped advisory FileStream locks auto-release on process exit.
public static class ActivityGuard
{
    static string Key(string directory)
    {
        var path = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        if (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) path = path.ToUpperInvariant();
        var user = Environment.UserName;
        if (OperatingSystem.IsWindows())
        {
            using var identity = System.Security.Principal.WindowsIdentity.GetCurrent();
            user = identity.User!.Value;
        }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{user}\n{path}")))[..24];
    }

    public static IDisposable Enter(bool cleaning) => Acquire(cleaning, Key(History.Root));

    // Hold the profile lease before reading settings. Separate profiles may share a database.
    public static IDisposable? EnterStorage(bool cleaning, string directory)
    {
        var key = Key(directory);
        return key == Key(History.Root) ? null : Acquire(cleaning, key);
    }

    static IDisposable Acquire(bool cleaning, string key) =>
        OperatingSystem.IsWindows() ? EnterWindows(cleaning, key) : EnterUnix(cleaning, key);

    [SupportedOSPlatform("windows")]
    static IDisposable EnterWindows(bool cleaning, string key)
    {
        var tasks = @"Local\AgentRally-ActiveTasks-" + key;
        var cleanup = @"Local\AgentRally-Cleanup-" + key;
        var lease = new EventWaitHandle(false, EventResetMode.ManualReset, cleaning ? cleanup : tasks, out var first);
        try
        {
            if (cleaning && !first) throw new IOException("AgentRally cleanup is already running.");
            if (EventWaitHandle.TryOpenExisting(cleaning ? tasks : cleanup, out var busy))
            {
                busy.Dispose();
                throw new IOException("AgentRally is busy. Wait for tasks and cleanup to finish.");
            }
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }

    static IDisposable EnterUnix(bool cleaning, string key)
    {
        var path = Path.Combine(Path.GetTempPath(), $"agent-rally-activity-{key}.lock");
        try
        {
            return cleaning
                ? new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None)
                : new FileStream(path, FileMode.OpenOrCreate, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException("AgentRally is busy. Wait for tasks and cleanup to finish.", ex);
        }
    }
}

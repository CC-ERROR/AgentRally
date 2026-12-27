using System.Runtime.Versioning;

namespace AgentRally.Core;

// Windows closes these handles even if an ask process crashes. Concurrent asks
// share one handle name, including --no-save turns that have no database row.
[SupportedOSPlatform("windows")]
public static class ActivityGuard
{
    const string Tasks = @"Local\AgentRally-ActiveTasks";
    const string Cleanup = @"Local\AgentRally-Cleanup";

    public static IDisposable Enter(bool cleaning)
    {
        var lease = new EventWaitHandle(false, EventResetMode.ManualReset, cleaning ? Cleanup : Tasks, out var first);
        try
        {
            if (cleaning && !first) throw new IOException("AgentRally cleanup is already running.");
            if (EventWaitHandle.TryOpenExisting(cleaning ? Tasks : Cleanup, out var busy))
            {
                busy.Dispose();
                throw new IOException("AgentRally is busy. Wait for tasks and cleanup to finish.");
            }
            return lease;
        }
        catch { lease.Dispose(); throw; }
    }
}

namespace AgentRally.Core;

// One watch per provider invocation. Local scans and previous turns consume no idle time.
internal sealed class IdleWatch : IAsyncDisposable
{
    readonly CancellationTokenSource stop;
    readonly TimeProvider clock;
    readonly TimeSpan limit;
    readonly ITimer timer;
    long lastProgress;

    public CancellationToken Token => stop.Token;

    public IdleWatch(int minutes, CancellationToken userStop, TimeProvider clock)
    {
        this.clock = clock;
        stop = CancellationTokenSource.CreateLinkedTokenSource(userStop);
        limit = TimeSpan.FromMinutes(minutes);
        Progress();
        timer = clock.CreateTimer(Check, null, limit, Timeout.InfiniteTimeSpan);
    }

    public void Progress() => Interlocked.Exchange(ref lastProgress, clock.GetTimestamp());

    // Recompute from the monotonic timestamp so a queued tick cannot expire a recently active turn.
    void Check(object? _)
    {
        var remaining = limit - clock.GetElapsedTime(Interlocked.Read(ref lastProgress));
        if (remaining <= TimeSpan.Zero) stop.Cancel();
        else timer.Change(remaining, Timeout.InfiniteTimeSpan);
    }

    public async ValueTask DisposeAsync()
    {
        await timer.DisposeAsync();
        stop.Dispose();
    }
}

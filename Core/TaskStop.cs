using System.IO.Pipes;

namespace AgentRally.Core;

// One local, current-user endpoint per saved turn. No persistent cancellation files.
public static class TaskStop
{
    static string Name(Guid id) => $"AgentRally-stop-{id:N}";

    public static async Task Listen(string key, CancellationTokenSource user, CancellationToken finished)
    {
        try
        {
            using var pipe = new NamedPipeServerStream(Name(Guid.Parse(key)), PipeDirection.Out, 1,
                PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.WaitForConnectionAsync(finished).ConfigureAwait(false);
            if (finished.IsCancellationRequested) return;
            var cancelling = user.CancelAsync();
            await pipe.WriteAsync(new byte[] { 1 }).ConfigureAwait(false);
            await cancelling.ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            // The CLI remains cancellable via Ctrl+C if the desktop disconnects.
        }
    }

    public static async Task<bool> Request(string key)
    {
        if (!Guid.TryParseExact(key, "D", out var id)) return false;
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(2));
        try
        {
            using var pipe = new NamedPipeClientStream(".", Name(id), PipeDirection.In,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(1000, limit.Token).ConfigureAwait(false);
            var ack = new byte[1];
            return await pipe.ReadAsync(ack, limit.Token).ConfigureAwait(false) == 1 && ack[0] == 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or OperationCanceledException or TimeoutException)
        {
            return false;
        }
    }
}

using AgentRally.Core;
using System.Net.Sockets;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;

namespace Desktop;

/// <summary>
/// Cross-platform single-instance guard per (executable path, AGENT_RALLY_HOME).
/// Windows uses a named EventWaitHandle; macOS/Linux uses a Unix domain socket.
/// </summary>
public sealed class SingleInstanceGuard : IDisposable
{
    EventWaitHandle? winHandle;
    RegisteredWaitHandle? winListener;
    Socket? unixListener;
    CancellationTokenSource? unixCancel;
    FileStream? unixLease;

    public bool IsPrimary { get; private set; }

    public static SingleInstanceGuard Acquire(Action onActivate)
    {
        var guard = new SingleInstanceGuard();
        var raw = $"{Environment.ProcessPath}\n{History.Root}";
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? raw.ToUpperInvariant() : raw)));

        if (OperatingSystem.IsWindows())
            guard.AcquireWindows(key, onActivate);
        else
            guard.AcquireUnix(key[..24], onActivate);
        return guard;
    }

    [SupportedOSPlatform("windows")]
    void AcquireWindows(string key, Action onActivate)
    {
        winHandle = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\AgentRally-" + key, out var first);
        if (!first)
        {
            winHandle.Set();
            winHandle.Dispose();
            winHandle = null;
            IsPrimary = false;
            return;
        }
        IsPrimary = true;
        winListener = ThreadPool.RegisterWaitForSingleObject(winHandle, (_, _) => onActivate(), null, Timeout.Infinite, false);
    }

    void AcquireUnix(string shortKey, Action onActivate)
    {
        // Elect the owner before touching the socket. Only the lease holder may
        // reclaim a stale endpoint after a crash. Keep the lock file across runs.
        var path = Path.Combine(Path.GetTempPath(), $"ar-{shortKey}.sock");
        var endpoint = new UnixDomainSocketEndPoint(path);
        for (int attempt = 0; ; attempt++)
        {
            try
            {
                unixLease = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                break;
            }
            catch (IOException) when (attempt < 40)
            {
                try
                {
                    using var client = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
                    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
                    client.ConnectAsync(endpoint, timeout.Token).AsTask().GetAwaiter().GetResult();
                    client.Send("ACTIVATE"u8);
                    return;
                }
                catch (SocketException) { Thread.Sleep(25); }
                catch (OperationCanceledException) { return; }
            }
        }

        try
        {
            if (File.Exists(path)) File.Delete(path);
            unixListener = new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified);
            unixListener.Bind(endpoint);
            unixListener.Listen(16);
            unixCancel = new CancellationTokenSource();
            IsPrimary = true;
            _ = AcceptLoopAsync(unixListener, onActivate, unixCancel.Token);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    static async Task AcceptLoopAsync(Socket server, Action onActivate, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                using var client = await server.AcceptAsync(token).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
                timeout.CancelAfter(TimeSpan.FromSeconds(1));
                var buffer = new byte[8];
                using var stream = new NetworkStream(client);
                await stream.ReadExactlyAsync(buffer, timeout.Token).ConfigureAwait(false);
                if (buffer.AsSpan().SequenceEqual("ACTIVATE"u8)) onActivate();
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested) { }
            catch (OperationCanceledException) { break; }
            catch (IOException) { }
            catch (ObjectDisposedException) { break; }
            catch (SocketException) when (!token.IsCancellationRequested) { await Task.Delay(50).ConfigureAwait(false); }
            catch (SocketException) { break; }
        }
    }

    public void Dispose()
    {
        winListener?.Unregister(null);
        winListener = null;
        winHandle?.Dispose();
        winHandle = null;

        try { unixCancel?.Cancel(); } catch (ObjectDisposedException) { }
        unixCancel?.Dispose();
        unixCancel = null;
        try { unixListener?.Dispose(); } catch { }
        unixListener = null;
        unixLease?.Dispose();
        unixLease = null;
    }
}

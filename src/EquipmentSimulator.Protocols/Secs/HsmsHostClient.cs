using System.Collections.Concurrent;
using System.Net.Sockets;
using System.Threading.Channels;

namespace EquipmentSimulator.Protocols.Secs;

/// <summary>
/// Minimal HSMS active-mode host (the MES/host side), used by the tests and
/// the demo: connects, selects, sends primaries and awaits matching
/// secondaries by system bytes, and queues unsolicited S6F11 event reports
/// (auto-acknowledging them with S6F12).
/// </summary>
public sealed class HsmsHostClient : IAsyncDisposable
{
    private readonly TcpClient _client = new();
    private readonly ConcurrentDictionary<uint, TaskCompletionSource<HsmsMessage>> _pending = new();
    private readonly Channel<HsmsMessage> _events = Channel.CreateUnbounded<HsmsMessage>();
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private NetworkStream? _stream;
    private Task? _readLoop;
    private uint _systemBytes;

    public static async Task<HsmsHostClient> ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        var c = new HsmsHostClient();
        await c._client.ConnectAsync(host, port, ct).ConfigureAwait(false);
        c._stream = c._client.GetStream();
        c._readLoop = c.ReadLoopAsync();
        var rsp = await c.RequestAsync(HsmsMessage.Control(HsmsType.SelectReq, c.NextSystemBytes()), TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        if (rsp.Type != HsmsType.SelectRsp || rsp.Function != 0)
        {
            throw new InvalidOperationException($"HSMS select failed: {rsp.Type} status {rsp.Function}");
        }

        return c;
    }

    public uint NextSystemBytes() => Interlocked.Increment(ref _systemBytes);

    /// <summary>Sends a primary data message with the W-bit set and waits for its reply.</summary>
    public Task<HsmsMessage> SendAsync(byte stream, byte function, SecsItem? body, TimeSpan? timeout = null) =>
        RequestAsync(HsmsMessage.Data(stream, function, true, NextSystemBytes(), body), timeout ?? TimeSpan.FromSeconds(5));

    public Task<HsmsMessage> LinktestAsync() =>
        RequestAsync(HsmsMessage.Control(HsmsType.LinktestReq, NextSystemBytes()), TimeSpan.FromSeconds(5));

    /// <summary>Writes a raw message and waits for any reply with the same system bytes (T3-style timeout).</summary>
    public async Task<HsmsMessage> RequestAsync(HsmsMessage message, TimeSpan timeout)
    {
        var tcs = new TaskCompletionSource<HsmsMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[message.SystemBytes] = tcs;
        await WriteAsync(message).ConfigureAwait(false);
        var done = await Task.WhenAny(tcs.Task, Task.Delay(timeout)).ConfigureAwait(false);
        _pending.TryRemove(message.SystemBytes, out _);
        return done == tcs.Task ? await tcs.Task.ConfigureAwait(false) : throw new TimeoutException($"No reply to {message.Name} within {timeout.TotalSeconds}s (T3).");
    }

    /// <summary>Waits for the next S6F11 event report.</summary>
    public async Task<HsmsMessage> NextEventAsync(TimeSpan timeout)
    {
        using var cts = new CancellationTokenSource(timeout);
        return await _events.Reader.ReadAsync(cts.Token).ConfigureAwait(false);
    }

    public Task WriteAsync(HsmsMessage message) => WriteRawAsync(message.Encode());

    public async Task WriteRawAsync(byte[] frame)
    {
        await _writeLock.WaitAsync().ConfigureAwait(false);
        try
        {
            await _stream!.WriteAsync(frame).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task ReadLoopAsync()
    {
        try
        {
            while (true)
            {
                var m = await HsmsMessage.ReadAsync(_stream!, _cts.Token).ConfigureAwait(false);
                if (m is null)
                {
                    break;
                }

                if (m.Type == HsmsType.Data && m.Stream == 6 && m.Function == 11)
                {
                    await _events.Writer.WriteAsync(m).ConfigureAwait(false);
                    await WriteAsync(HsmsMessage.Data(6, 12, false, m.SystemBytes, SecsItem.B(0))).ConfigureAwait(false);
                }
                else if (_pending.TryGetValue(m.SystemBytes, out var tcs))
                {
                    tcs.TrySetResult(m);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException or InvalidDataException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await WriteAsync(HsmsMessage.Control(HsmsType.SeparateReq, NextSystemBytes())).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
        }

        _cts.Cancel();
        _client.Dispose();
        if (_readLoop is not null)
        {
            await _readLoop.ConfigureAwait(false);
        }

        _cts.Dispose();
        _writeLock.Dispose();
    }
}

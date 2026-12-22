using System.Net;
using System.Net.Sockets;

namespace EquipmentSimulator.Protocols.Secs;

/// <summary>
/// HSMS passive-mode endpoint (the equipment side): accepts one host
/// connection at a time, answers Select/Linktest/Separate control messages,
/// hands data messages to <see cref="GemEquipmentHandler"/>, and pushes S6F11
/// event reports to the selected host when equipment state changes.
/// Simplified SEMI E37: no T5/T6/T7/T8 timers.
/// </summary>
public sealed class HsmsServer : IAsyncDisposable
{
    private readonly GemEquipmentHandler _handler;
    private readonly EquipmentCommandGateway _gateway;
    private readonly TcpListener _listener;
    private readonly CancellationTokenSource _cts = new();
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private Task? _acceptLoop;
    private NetworkStream? _selectedStream;
    private uint _systemBytes = 0x10000;

    public HsmsServer(EquipmentCommandGateway gateway, IPAddress address, int port)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _handler = new GemEquipmentHandler(gateway);
        _listener = new TcpListener(address, port);
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public void Start()
    {
        _listener.Start();
        _gateway.EventRaised += OnEquipmentEvent;
        _acceptLoop = AcceptLoopAsync(_cts.Token);
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            using (client)
            {
                await ServeAsync(client.GetStream(), ct).ConfigureAwait(false);
            }
        }
    }

    private async Task ServeAsync(NetworkStream stream, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var message = await HsmsMessage.ReadAsync(stream, ct).ConfigureAwait(false);
                if (message is null)
                {
                    break;
                }

                switch (message.Type)
                {
                    case HsmsType.SelectReq:
                        _selectedStream = stream;
                        await SendAsync(stream, HsmsMessage.Control(HsmsType.SelectRsp, message.SystemBytes), ct).ConfigureAwait(false);
                        break;
                    case HsmsType.LinktestReq:
                        await SendAsync(stream, HsmsMessage.Control(HsmsType.LinktestRsp, message.SystemBytes), ct).ConfigureAwait(false);
                        break;
                    case HsmsType.SeparateReq:
                        return;
                    case HsmsType.Data when _selectedStream == stream:
                        var reply = _handler.Handle(message);
                        if (reply is not null)
                        {
                            await SendAsync(stream, reply, ct).ConfigureAwait(false);
                        }

                        break;
                    default:
                        // Data before Select, or an unsupported control type: Reject.req (reason 4 = not selected / 1 = not supported).
                        var reason = message.Type == HsmsType.Data ? (byte)4 : (byte)1;
                        await SendAsync(stream, new HsmsMessage(message.SessionId, (byte)message.Type, reason, false, HsmsType.RejectReq, message.SystemBytes, null), ct).ConfigureAwait(false);
                        break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
        {
            // Connection dropped or sent garbage: close it and wait for the next host.
        }
        finally
        {
            if (_selectedStream == stream)
            {
                _selectedStream = null;
            }
        }
    }

    private void OnEquipmentEvent(EquipmentEvent e)
    {
        var stream = _selectedStream;
        if (stream is null)
        {
            return;
        }

        var report = _handler.BuildEventReport(e, Interlocked.Increment(ref _systemBytes));
        try
        {
            SendAsync(stream, report, _cts.Token).GetAwaiter().GetResult();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or OperationCanceledException)
        {
            // Host went away; events are not spooled in this simplified implementation.
        }
    }

    private async Task SendAsync(Stream stream, HsmsMessage message, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(message.Encode(), ct).ConfigureAwait(false);
            await stream.FlushAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _gateway.EventRaised -= OnEquipmentEvent;
        _cts.Cancel();
        _listener.Stop();
        if (_acceptLoop is not null)
        {
            await _acceptLoop.ConfigureAwait(false);
        }

        _cts.Dispose();
        _writeLock.Dispose();
    }
}

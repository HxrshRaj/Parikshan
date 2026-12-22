using System.Net;
using System.Net.Sockets;
using NModbus;

namespace EquipmentSimulator.Protocols.Modbus;

/// <summary>Modbus TCP slave (server) on top of NModbus, exposing <see cref="EquipmentDataStore"/> as unit 1.</summary>
public sealed class ModbusTcpServer : IAsyncDisposable
{
    private readonly TcpListener _listener;
    private readonly IModbusSlaveNetwork _network;
    private readonly CancellationTokenSource _cts = new();
    private Task? _listenTask;

    public ModbusTcpServer(EquipmentCommandGateway gateway, IPAddress address, int port, string runRecipeId)
    {
        _listener = new TcpListener(address, port);
        var factory = new ModbusFactory();
        _network = factory.CreateSlaveNetwork(_listener);
        _network.AddSlave(factory.CreateSlave(ModbusRegisterMap.UnitId, new EquipmentDataStore(gateway, runRecipeId)));
    }

    public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

    public void Start()
    {
        _listener.Start();
        _listenTask = _network.ListenAsync(_cts.Token);
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        _listener.Stop();
        if (_listenTask is not null)
        {
            try
            {
                await _listenTask.ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException or InvalidOperationException)
            {
            }
        }

        _network.Dispose();
        _cts.Dispose();
    }
}

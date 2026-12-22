using System.Net;
using EquipmentSimulator.Core.Recipes;
using EquipmentSimulator.Protocols.Modbus;
using EquipmentSimulator.Protocols.OpcUa;
using EquipmentSimulator.Protocols.Secs;
using Microsoft.Extensions.Hosting;

namespace EquipmentSimulator.Protocols;

/// <summary>Configuration section <c>Protocols</c>.</summary>
public sealed class ProtocolOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Address the Modbus and HSMS listeners bind to. Loopback by default: the simulator has no authentication.</summary>
    public string BindAddress { get; set; } = "127.0.0.1";

    public int OpcUaPort { get; set; } = 4840;

    public int ModbusPort { get; set; } = 5020;

    public int HsmsPort { get; set; } = 5000;

    public string PkiRoot { get; set; } = Path.Combine(AppContext.BaseDirectory, "pki");

    /// <summary>Recipe the Modbus RUN command (code 4) executes; must have an approved active version.</summary>
    public string ModbusRunRecipeId { get; set; } = RecipeSeed.PlasmaEtch;
}

/// <summary>Starts the OPC UA, Modbus TCP and HSMS (SECS/GEM) servers with the web host and stops them with it.</summary>
public sealed class ProtocolHostedService : IHostedService, IAsyncDisposable
{
    private readonly EquipmentCommandGateway _gateway;
    private readonly ProtocolOptions _options;
    private RobotOpcUaServer? _opcUa;
    private ModbusTcpServer? _modbus;
    private HsmsServer? _hsms;

    public ProtocolHostedService(EquipmentCommandGateway gateway, ProtocolOptions options)
    {
        _gateway = gateway;
        _options = options;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        if (!_options.Enabled)
        {
            return;
        }

        var address = IPAddress.Parse(_options.BindAddress);
        _modbus = new ModbusTcpServer(_gateway, address, _options.ModbusPort, _options.ModbusRunRecipeId);
        _modbus.Start();
        _hsms = new HsmsServer(_gateway, address, _options.HsmsPort);
        _hsms.Start();
        _opcUa = new RobotOpcUaServer(_gateway, _options.OpcUaPort, _options.PkiRoot);
        await _opcUa.StartAsync().ConfigureAwait(false);
    }

    public async Task StopAsync(CancellationToken cancellationToken) => await DisposeAsync().ConfigureAwait(false);

    public async ValueTask DisposeAsync()
    {
        // The host calls StopAsync and later DisposeAsync; if a stop overruns the host's
        // shutdown timeout the two can overlap. Swap each field to null first so every
        // server is stopped exactly once.
        if (Interlocked.Exchange(ref _opcUa, null) is { } opcUa)
        {
            await opcUa.DisposeAsync().ConfigureAwait(false);
        }

        if (Interlocked.Exchange(ref _modbus, null) is { } modbus)
        {
            await modbus.DisposeAsync().ConfigureAwait(false);
        }

        if (Interlocked.Exchange(ref _hsms, null) is { } hsms)
        {
            await hsms.DisposeAsync().ConfigureAwait(false);
        }
    }
}

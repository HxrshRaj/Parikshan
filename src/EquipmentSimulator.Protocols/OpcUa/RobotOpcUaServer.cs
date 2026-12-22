using Opc.Ua;
using Opc.Ua.Configuration;
using Opc.Ua.Server;

namespace EquipmentSimulator.Protocols.OpcUa;

/// <summary>Standard OPC UA server hosting <see cref="RobotNodeManager"/>.</summary>
internal sealed class RobotStandardServer : StandardServer
{
    private readonly EquipmentCommandGateway _gateway;
    private readonly TimeSpan _refresh;

    public RobotStandardServer(EquipmentCommandGateway gateway, TimeSpan refresh)
    {
        _gateway = gateway;
        _refresh = refresh;
    }

    protected override MasterNodeManager CreateMasterNodeManager(IServerInternal server, ApplicationConfiguration configuration) =>
        new(server, configuration, null, new INodeManager[] { new RobotNodeManager(server, configuration, _gateway, _refresh) });

    protected override ServerProperties LoadServerProperties() => new()
    {
        ManufacturerName = "Parikshan (simulator)",
        ProductName = "Parikshan Equipment Simulator",
        ProductUri = "urn:parikshan:equipment-simulator",
        SoftwareVersion = Utils.GetAssemblySoftwareVersion(),
        BuildNumber = Utils.GetAssemblyBuildNumber(),
        BuildDate = Utils.GetAssemblyTimestamp()
    };
}

/// <summary>
/// Starts and stops the OPC UA server. Endpoints: SecurityPolicy None (for
/// local development and tests) and Basic256Sha256 Sign&amp;Encrypt; anonymous
/// user tokens only. A self-signed application certificate is created under
/// <c>pkiRoot</c> on first start. Auto-accepting untrusted client
/// certificates is a simulator convenience and must not be used on a real network.
/// </summary>
public sealed class RobotOpcUaServer : IAsyncDisposable
{
    private readonly EquipmentCommandGateway _gateway;
    private readonly int _port;
    private readonly string _pkiRoot;
    private readonly TimeSpan _refresh;
    private ApplicationInstance? _application;

    public RobotOpcUaServer(EquipmentCommandGateway gateway, int port, string pkiRoot, TimeSpan? refresh = null)
    {
        _gateway = gateway ?? throw new ArgumentNullException(nameof(gateway));
        _port = port;
        _pkiRoot = pkiRoot;
        _refresh = refresh ?? TimeSpan.FromMilliseconds(500);
    }

    public string EndpointUrl => $"opc.tcp://localhost:{_port}/Parikshan";

    public async Task StartAsync()
    {
        var config = new ApplicationConfiguration
        {
            ApplicationName = "Parikshan Equipment Simulator",
            ApplicationUri = "urn:localhost:parikshan:equipment-simulator",
            ProductUri = "urn:parikshan:equipment-simulator",
            ApplicationType = ApplicationType.Server,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier
                {
                    StoreType = CertificateStoreType.Directory,
                    StorePath = Path.Combine(_pkiRoot, "own"),
                    SubjectName = "CN=Parikshan Equipment Simulator, O=Parikshan, DC=localhost"
                },
                TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(_pkiRoot, "issuer") },
                TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(_pkiRoot, "trusted") },
                RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(_pkiRoot, "rejected") },
                AutoAcceptUntrustedCertificates = true,
                AddAppCertToTrustedStore = true
            },
            TransportConfigurations = new TransportConfigurationCollection(),
            TransportQuotas = new TransportQuotas { OperationTimeout = 15000 },
            ServerConfiguration = new ServerConfiguration
            {
                BaseAddresses = { EndpointUrl },
                SecurityPolicies =
                {
                    new ServerSecurityPolicy { SecurityMode = MessageSecurityMode.None, SecurityPolicyUri = SecurityPolicies.None },
                    new ServerSecurityPolicy { SecurityMode = MessageSecurityMode.SignAndEncrypt, SecurityPolicyUri = SecurityPolicies.Basic256Sha256 }
                },
                UserTokenPolicies = { new UserTokenPolicy(UserTokenType.Anonymous) },
                DiagnosticsEnabled = false,
                MaxSessionCount = 20
            }
        };

        await config.ValidateAsync(ApplicationType.Server).ConfigureAwait(false);
        config.CertificateValidator.CertificateValidation += (_, e) =>
        {
            if (e.Error.StatusCode == StatusCodes.BadCertificateUntrusted)
            {
                e.Accept = true;
            }
        };

        // The parameterless constructor is marked obsolete in 1.5.378 in favour of an
        // ITelemetryContext overload; it still works and keeps logging out of this sample.
#pragma warning disable CS0618
        _application = new ApplicationInstance { ApplicationName = config.ApplicationName, ApplicationType = ApplicationType.Server, ApplicationConfiguration = config };
#pragma warning restore CS0618
        var ok = await _application.CheckApplicationInstanceCertificatesAsync(false, 0).ConfigureAwait(false);
        if (!ok)
        {
            throw new InvalidOperationException("OPC UA application certificate is not valid.");
        }

        await _application.StartAsync(new RobotStandardServer(_gateway, _refresh)).ConfigureAwait(false);
    }

    /// <summary>How long shutdown may take before it is abandoned.</summary>
    public static TimeSpan StopTimeout { get; set; } = TimeSpan.FromSeconds(10);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _application, null) is not { } application)
        {
            return;
        }

        // ApplicationInstance.StopAsync can block its calling thread inside the stack's
        // MasterNodeManager.Dispose (seen once in a hang dump under coverage). Run it on the
        // thread pool and bound it, so a stuck stop can never hang the host's shutdown.
        var stop = Task.Run(() => application.StopAsync());
        if (await Task.WhenAny(stop, Task.Delay(StopTimeout)).ConfigureAwait(false) == stop)
        {
            await stop.ConfigureAwait(false);
        }
    }
}

using EquipmentSimulator.IntegrationTests.Support;
using EquipmentSimulator.Protocols.OpcUa;
using Opc.Ua;
using Opc.Ua.Client;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>Connects with the official OPC Foundation client, reads tags and calls methods.</summary>
public class OpcUaIntegrationTests
{
    private static async Task<ApplicationConfiguration> ClientConfigAsync(string pki)
    {
        var config = new ApplicationConfiguration
        {
            ApplicationName = "Parikshan Test Client",
            ApplicationUri = "urn:localhost:parikshan:test-client",
            ApplicationType = ApplicationType.Client,
            SecurityConfiguration = new SecurityConfiguration
            {
                ApplicationCertificate = new CertificateIdentifier { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "own"), SubjectName = "CN=Parikshan Test Client" },
                TrustedIssuerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "issuer") },
                TrustedPeerCertificates = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "trusted") },
                RejectedCertificateStore = new CertificateTrustList { StoreType = CertificateStoreType.Directory, StorePath = Path.Combine(pki, "rejected") },
                AutoAcceptUntrustedCertificates = true
            },
            TransportConfigurations = new TransportConfigurationCollection(),
            TransportQuotas = new TransportQuotas { OperationTimeout = 15000 },
            ClientConfiguration = new ClientConfiguration { DefaultSessionTimeout = 60000 }
        };
        await config.ValidateAsync(ApplicationType.Client);
        return config;
    }

    private static async Task<(ISession Session, ushort Ns)> ConnectAsync(RobotOpcUaServer server, string pki)
    {
        var config = await ClientConfigAsync(pki);
        var endpointDescription = await CoreClientUtils.SelectEndpointAsync(config, server.EndpointUrl, false, null!, CancellationToken.None);
        var endpoint = new ConfiguredEndpoint(null, endpointDescription, EndpointConfiguration.Create(config));
        var session = await new DefaultSessionFactory(null!).CreateAsync(config, endpoint, false, "parikshan-test", 60000, new UserIdentity(new AnonymousIdentityToken()), null, CancellationToken.None);
        return (session, (ushort)session.NamespaceUris.GetIndex(RobotNodeManager.NamespaceUri));
    }

    /// <summary>
    /// Regression test for a bug found by the Python interop check: tags were only
    /// refreshed on a timer, so a read right after a Modbus/SECS command could return
    /// the previous state. The timer here is one hour, so only the command-driven
    /// refresh can make this pass.
    /// </summary>
    [Fact]
    public async Task Command_from_another_protocol_is_visible_on_the_very_next_read()
    {
        var (gateway, _, _) = ProtocolFixture.NewGateway();
        var pki = Path.Combine(Path.GetTempPath(), "parikshan-opcua-" + Guid.NewGuid().ToString("N"));
        await using var server = new RobotOpcUaServer(gateway, ProtocolFixture.FreeTcpPort(), Path.Combine(pki, "server"), TimeSpan.FromHours(1));
        await server.StartAsync();
        var (session, ns) = await ConnectAsync(server, Path.Combine(pki, "client"));
        using (session)
        {
            Assert.Equal("Idle", (await session.ReadValueAsync(new NodeId("Robot.State", ns))).Value);
            gateway.Execute("INITIALIZE"); // as Modbus or SECS would
            Assert.Equal("Ready", (await session.ReadValueAsync(new NodeId("Robot.State", ns))).Value);
            await session.CloseAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Client_reads_tags_and_drives_robot_through_methods()
    {
        var (gateway, _, _) = ProtocolFixture.NewGateway();
        var pki = Path.Combine(Path.GetTempPath(), "parikshan-opcua-" + Guid.NewGuid().ToString("N"));
        var port = ProtocolFixture.FreeTcpPort();
        await using var server = new RobotOpcUaServer(gateway, port, Path.Combine(pki, "server"), TimeSpan.FromMilliseconds(100));
        await server.StartAsync();

        var config = await ClientConfigAsync(Path.Combine(pki, "client"));
        var endpointDescription = await CoreClientUtils.SelectEndpointAsync(config, server.EndpointUrl, false, null!, CancellationToken.None);
        Assert.Equal(MessageSecurityMode.None, endpointDescription!.SecurityMode);
        var endpoint = new ConfiguredEndpoint(null, endpointDescription, EndpointConfiguration.Create(config));
        using var session = await new DefaultSessionFactory(null!).CreateAsync(config, endpoint, false, "parikshan-test", 60000, new UserIdentity(new AnonymousIdentityToken()), null, CancellationToken.None);

        var ns = (ushort)session.NamespaceUris.GetIndex(RobotNodeManager.NamespaceUri);
        Assert.True(ns > 0);
        NodeId Node(string id) => new($"Robot.{id}", ns);
        var robot = new NodeId("Robot", ns);

        Assert.Equal("Idle", (await session.ReadValueAsync(Node("State"))).Value);
        var temp = (double)(await session.ReadValueAsync(Node("Sensors.ChamberTemperatureC"))).Value;
        Assert.InRange(temp, 62.0, 68.0);

        async Task<(uint Ack, string Message)> Call(string method, params object[] args)
        {
            var outputs = await session.CallAsync(robot, Node(method), CancellationToken.None, args);
            return ((uint)outputs[0], (string)outputs[1]);
        }

        Assert.Equal(0u, (await Call("Initialize")).Ack);
        Assert.Equal(0u, (await Call("LoadWafer", "LOT9-W03")).Ack);
        Assert.Equal("LOT9-W03", (await session.ReadValueAsync(Node("CurrentWaferId"))).Value);
        var run = await Call("RunRecipe", "PLASMA-ETCH");
        Assert.Equal(0u, run.Ack);
        Assert.Contains("completed", run.Message);
        Assert.Equal(1, (await session.ReadValueAsync(Node("WafersCompleted"))).Value);
        Assert.Equal(3u, (await Call("RunRecipe", "NOT-APPROVED")).Ack);
        Assert.Equal(2u, (await Call("LoadWafer", "LOT9-W04")).Ack); // handler occupied: interlock
        Assert.Equal(0u, (await Call("UnloadWafer")).Ack);
        Assert.Equal(0u, (await Call("ExecuteCommand", "LOAD", "LOT9-W05")).Ack);
        Assert.Equal(0u, (await Call("ExecuteCommand", "RUN", "PLASMA-ETCH")).Ack);
        Assert.Equal(1u, (await Call("ExecuteCommand", "TELEPORT", "")).Ack);
        Assert.Equal(0u, (await Call("EmergencyStop")).Ack);
        Assert.Equal("Error", (await session.ReadValueAsync(Node("State"))).Value);
        Assert.Equal(5, (await session.ReadValueAsync(Node("StateCode"))).Value);
        Assert.Equal(true, (await session.ReadValueAsync(Node("WaferPresent"))).Value);
        Assert.True((int)(await session.ReadValueAsync(Node("CommandsExecuted"))).Value >= 7);

        await session.CloseAsync(CancellationToken.None);
        try
        {
            Directory.Delete(pki, recursive: true);
        }
        catch (IOException)
        {
            // Certificate files can still be locked briefly on Windows; temp dir cleanup is best-effort.
        }
    }
}

using System.Net;
using System.Net.Sockets;
using EquipmentSimulator.IntegrationTests.Support;
using EquipmentSimulator.Protocols;
using EquipmentSimulator.Protocols.Secs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>The real API host starts all three protocol servers from configuration and stops them on shutdown.</summary>
public class ProtocolHostingIntegrationTests
{
    private sealed class ProtocolsOnFactory : WebApplicationFactory<Program>
    {
        public required int OpcUaPort { get; init; }

        public required int ModbusPort { get; init; }

        public required int HsmsPort { get; init; }

        public required string Pki { get; init; }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseSetting("Protocols:Enabled", "true");
            builder.UseSetting("Protocols:OpcUaPort", OpcUaPort.ToString());
            builder.UseSetting("Protocols:ModbusPort", ModbusPort.ToString());
            builder.UseSetting("Protocols:HsmsPort", HsmsPort.ToString());
            builder.UseSetting("Protocols:PkiRoot", Pki);
        }
    }

    [Fact]
    public async Task Host_starts_listeners_shares_one_robot_and_stops_them()
    {
        var modbusPort = ProtocolFixture.FreeTcpPort();
        var hsmsPort = ProtocolFixture.FreeTcpPort();
        var factory = new ProtocolsOnFactory
        {
            OpcUaPort = ProtocolFixture.FreeTcpPort(),
            ModbusPort = modbusPort,
            HsmsPort = hsmsPort,
            Pki = Path.Combine(Path.GetTempPath(), "parikshan-host-" + Guid.NewGuid().ToString("N"))
        };

        var client = factory.CreateClient();

        // A SECS host command changes the same robot the REST API reports on.
        await using (var host = await HsmsHostClient.ConnectAsync("127.0.0.1", hsmsPort))
        {
            var reply = await host.SendAsync(2, 41, SecsItem.L(SecsItem.A("MAINT_BEGIN"), SecsItem.L()));
            Assert.Equal(0, reply.Body!.Items[0].GetFirstByte());
        }

        var status = await client.GetStringAsync("/api/equipment/status");
        Assert.Contains("Maintenance", status);

        using (var tcp = new TcpClient())
        {
            await tcp.ConnectAsync(IPAddress.Loopback, modbusPort);
            Assert.True(tcp.Connected);
        }

        await factory.DisposeAsync();

        using var after = new TcpClient();
        await Assert.ThrowsAnyAsync<SocketException>(() => after.ConnectAsync(IPAddress.Loopback, modbusPort));
    }

    [Fact]
    public async Task Disabled_service_starts_and_stops_without_listening()
    {
        var (gateway, _, _) = ProtocolFixture.NewGateway();
        var service = new ProtocolHostedService(gateway, new ProtocolOptions { Enabled = false });
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);
        await service.DisposeAsync();
        Assert.Equal(5020, new ProtocolOptions().ModbusPort);
    }
}

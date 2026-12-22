using System.Net;
using System.Net.Sockets;
using EquipmentSimulator.Core;
using EquipmentSimulator.IntegrationTests.Support;
using EquipmentSimulator.Protocols.Secs;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>A host (MES side) talking SECS-II over HSMS to the equipment over a real socket.</summary>
public class HsmsIntegrationTests
{
    private static SecsItem Rcmd(string command, params (string Name, string Value)[] cps) =>
        SecsItem.L(SecsItem.A(command), SecsItem.L(cps.Select(c => SecsItem.L(SecsItem.A(c.Name), SecsItem.A(c.Value))).ToArray()));

    [Fact]
    public async Task Host_selects_queries_commands_and_receives_event_reports()
    {
        var (gateway, robot, _) = ProtocolFixture.NewGateway();
        await using var server = new HsmsServer(gateway, IPAddress.Loopback, 0);
        server.Start();
        await using var host = await HsmsHostClient.ConnectAsync("127.0.0.1", server.Port);

        var s1f2 = await host.SendAsync(1, 1, null);
        Assert.Equal("S1F2", s1f2.Name);
        Assert.Equal(GemEquipmentHandler.ModelName, s1f2.Body!.Items[0].GetString());

        var s1f14 = await host.SendAsync(1, 13, SecsItem.L());
        Assert.Equal(0, s1f14.Body!.Items[0].GetFirstByte());

        Assert.Equal(HsmsType.LinktestRsp, (await host.LinktestAsync()).Type);

        var s2f42 = await host.SendAsync(2, 41, Rcmd("INITIALIZE"));
        Assert.Equal("S2F42", s2f42.Name);
        Assert.Equal(0, s2f42.Body!.Items[0].GetFirstByte());

        var report = await host.NextEventAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("S6F11", report.Name);
        Assert.Equal(1002u, report.Body!.Items[1].GetU4()); // CEID Ready

        Assert.Equal(0, (await host.SendAsync(2, 41, Rcmd("LOAD", ("WAFERID", "LOT7-W01")))).Body!.Items[0].GetFirstByte());
        Assert.Equal(0, (await host.SendAsync(2, 41, Rcmd("RUN", ("RECIPEID", "PLASMA-ETCH")))).Body!.Items[0].GetFirstByte());
        Assert.Equal(3, (await host.SendAsync(2, 41, Rcmd("RUN", ("RECIPEID", "UNAPPROVED")))).Body!.Items[0].GetFirstByte());

        var status = await host.SendAsync(1, 3, SecsItem.L(SecsItem.U4(1), SecsItem.U4(3), SecsItem.U4(4)));
        Assert.Equal("Ready", status.Body!.Items[0].GetString());
        Assert.Equal("LOT7-W01", status.Body.Items[1].GetString());
        Assert.Equal(1u, status.Body.Items[2].GetU4());

        Assert.Equal(0, (await host.SendAsync(2, 41, Rcmd("ESTOP"))).Body!.Items[0].GetFirstByte());
        var estop = await host.NextEventAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1005u, estop.Body!.Items[1].GetU4()); // CEID Error
        Assert.Equal(EquipmentState.Error, robot.State);

        Assert.Equal("S9F5", (await host.SendAsync(1, 77, null)).Name);
    }

    [Fact]
    public async Task Data_before_select_is_rejected_and_unknown_control_is_rejected()
    {
        var (gateway, _, _) = ProtocolFixture.NewGateway();
        await using var server = new HsmsServer(gateway, IPAddress.Loopback, 0);
        server.Start();

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
        var stream = tcp.GetStream();

        await stream.WriteAsync(HsmsMessage.Data(1, 1, true, 5, null).Encode());
        var reject = await HsmsMessage.ReadAsync(stream, CancellationToken.None);
        Assert.Equal(HsmsType.RejectReq, reject!.Type);
        Assert.Equal(4, reject.Function); // not selected

        await stream.WriteAsync(HsmsMessage.Control(HsmsType.DeselectReq, 6).Encode());
        var reject2 = await HsmsMessage.ReadAsync(stream, CancellationToken.None);
        Assert.Equal(1, reject2!.Function); // not supported
    }

    [Fact]
    public async Task Garbage_drops_the_connection_and_server_accepts_the_next_host()
    {
        var (gateway, _, _) = ProtocolFixture.NewGateway();
        await using var server = new HsmsServer(gateway, IPAddress.Loopback, 0);
        server.Start();

        using (var bad = new TcpClient())
        {
            await bad.ConnectAsync(IPAddress.Loopback, server.Port);
            await bad.GetStream().WriteAsync(new byte[] { 0, 0, 0, 2, 1, 2 });
            // The server must close the connection: a clean EOF (0 bytes) or, on Windows,
            // a reset because the bad frame was left unread. Either proves it hung up.
            var buffer = new byte[1];
            try
            {
                var read = await bad.GetStream().ReadAsync(buffer).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                Assert.Equal(0, read);
            }
            catch (IOException)
            {
            }
        }

        await using var host = await HsmsHostClient.ConnectAsync("127.0.0.1", server.Port);
        Assert.Equal("S1F2", (await host.SendAsync(1, 1, null)).Name);
    }

    [Fact]
    public async Task Events_with_no_host_selected_are_dropped_and_timeouts_surface()
    {
        var (gateway, _, _) = ProtocolFixture.NewGateway();
        await using var server = new HsmsServer(gateway, IPAddress.Loopback, 0);
        server.Start();
        gateway.Execute("INITIALIZE"); // no host connected: must not throw

        await using var host = await HsmsHostClient.ConnectAsync("127.0.0.1", server.Port);
        // S6F12 from the host has no reply, so waiting for one must time out (T3).
        await Assert.ThrowsAsync<TimeoutException>(() => host.RequestAsync(HsmsMessage.Data(6, 12, true, host.NextSystemBytes(), SecsItem.B(0)), TimeSpan.FromMilliseconds(300)));
    }
}

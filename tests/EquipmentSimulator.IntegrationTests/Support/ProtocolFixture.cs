using System.Net;
using System.Net.Sockets;
using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Random;
using EquipmentSimulator.Core.Recipes;
using EquipmentSimulator.Protocols;

namespace EquipmentSimulator.IntegrationTests.Support;

internal static class ProtocolFixture
{
    /// <summary>A gateway over a robot whose self-test and process steps never fail, so protocol tests are deterministic.</summary>
    public static (EquipmentCommandGateway Gateway, WaferHandlingRobot Robot, RecipeStore Store) NewGateway()
    {
        var options = new EquipmentOptions { InitializationFailureRate = 0.0 };
        var draws = Enumerable.Repeat(0.999999, 4096).ToArray();
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(draws), options);
        var store = RecipeSeed.CreateDefault();
        return (new EquipmentCommandGateway(robot, store, new SensorSampler(options, new SystemRandomSource(11))), robot, store);
    }

    public static int FreeTcpPort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}

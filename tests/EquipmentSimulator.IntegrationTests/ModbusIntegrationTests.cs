using System.Net;
using System.Net.Sockets;
using EquipmentSimulator.Core;
using EquipmentSimulator.IntegrationTests.Support;
using EquipmentSimulator.Protocols;
using EquipmentSimulator.Protocols.Modbus;
using NModbus;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>Drives the simulator as a PLC/SCADA master would: a real NModbus TCP master over a real socket.</summary>
public class ModbusIntegrationTests
{
    [Fact]
    public async Task Master_reads_tags_and_commands_a_full_cycle()
    {
        var (gateway, robot, _) = ProtocolFixture.NewGateway();
        await using var server = new ModbusTcpServer(gateway, IPAddress.Loopback, 0, "PLASMA-ETCH");
        server.Start();

        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
        using var master = new ModbusFactory().CreateMaster(tcp);
        const byte unit = ModbusRegisterMap.UnitId;

        Assert.Equal((ushort)EquipmentState.Idle, (await master.ReadInputRegistersAsync(unit, ModbusRegisterMap.IrStateCode, 1))[0]);

        foreach (ushort code in new ushort[] { 1, 2, 4 }) // INITIALIZE, LOAD, RUN
        {
            await master.WriteSingleRegisterAsync(unit, ModbusRegisterMap.HrCommand, code);
            Assert.Equal((ushort)CommandAck.Ok, (await master.ReadHoldingRegistersAsync(unit, ModbusRegisterMap.HrLastResult, 1))[0]);
        }

        var ir = await master.ReadInputRegistersAsync(unit, 0, 13);
        Assert.Equal((ushort)EquipmentState.Ready, ir[ModbusRegisterMap.IrStateCode]);
        Assert.Equal(1, ir[ModbusRegisterMap.IrWafersCompleted]);
        var temperature = (short)ir[ModbusRegisterMap.IrSensorBase] / ModbusRegisterMap.SensorScale;
        Assert.InRange(temperature, 62.0, 68.0);

        var di = await master.ReadInputsAsync(unit, 0, 5);
        Assert.True(di[ModbusRegisterMap.DiWaferPresent]);
        Assert.True(di[ModbusRegisterMap.DiReady]);

        // Interlock visible to the master: a second LOAD onto an occupied handler is refused.
        await master.WriteSingleRegisterAsync(unit, ModbusRegisterMap.HrCommand, 2);
        Assert.Equal((ushort)CommandAck.CannotPerformNow, (await master.ReadHoldingRegistersAsync(unit, ModbusRegisterMap.HrLastResult, 1))[0]);

        await master.WriteSingleCoilAsync(unit, ModbusRegisterMap.CoilEmergencyStop, true);
        Assert.Equal(EquipmentState.Error, robot.State);
        Assert.True((await master.ReadInputsAsync(unit, ModbusRegisterMap.DiFaulted, 1))[0]);

        await master.WriteMultipleRegistersAsync(unit, ModbusRegisterMap.HrCommand, new ushort[] { 7 });
        Assert.Equal(EquipmentState.Maintenance, robot.State);
        Assert.False((await master.ReadCoilsAsync(unit, 0, 1))[0]);
    }
}

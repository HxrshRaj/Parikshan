using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Recipes;
using EquipmentSimulator.Protocols;
using EquipmentSimulator.Protocols.Modbus;
using EquipmentSimulator.Protocols.Secs;
using EquipmentSimulator.UnitTests.Support;

namespace EquipmentSimulator.UnitTests.Protocols;

public class GatewayAndGemTests
{
    private static (EquipmentCommandGateway Gateway, WaferHandlingRobot Robot, RecipeStore Store) NewGateway(IEnumerable<double>? draws = null)
    {
        var options = new EquipmentOptions { InitializationFailureRate = 0.0 };
        var robot = new WaferHandlingRobot(draws is null ? RobotTestHelpers.NeverFail() : new Core.Random.ScriptedRandomSource(draws.ToArray()), options);
        var store = RecipeSeed.CreateDefault();
        return (new EquipmentCommandGateway(robot, store, new SensorSampler(options, new Core.Random.SystemRandomSource(1))), robot, store);
    }

    private static Dictionary<string, string> Recipe(string id = RecipeSeed.PlasmaEtch) => new() { ["recipeid"] = id };

    [Fact]
    public void Full_command_sequence_through_gateway()
    {
        var (g, robot, store) = NewGateway();
        var events = new List<EquipmentEvent>();
        g.EventRaised += events.Add;

        Assert.Equal(CommandAck.Ok, g.Execute("initialize").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("LOAD", new Dictionary<string, string> { ["WaferId"] = "W1" }).Ack);
        var run = g.Execute("RUN", Recipe());
        Assert.Equal(CommandAck.Ok, run.Ack);
        Assert.Contains("v1 completed 5 steps", run.Message);
        Assert.Equal(CommandAck.Ok, g.Execute("UNLOAD").Ack);

        var snap = g.Snapshot();
        Assert.Equal(1, snap.WafersCompleted);
        Assert.Equal(4, snap.CommandsExecuted);
        Assert.Equal(3, snap.Sensors.Count);
        Assert.Contains(store.AuditEntries, e => e.Action == "RUN");
        // Idle->Ready (Initialize goes through Initializing inside one call) then Ready->Ready on RUN: one event.
        Assert.Single(events);
        Assert.Equal(EquipmentCommandGateway.StateEventIds[EquipmentState.Ready], events[0].CollectionEventId);
        Assert.Equal(EquipmentState.Ready, robot.State);
    }

    [Fact]
    public void Stepwise_process_pause_resume_stop_and_maintenance()
    {
        var (g, robot, _) = NewGateway();
        g.Execute("INITIALIZE");
        g.Execute("LOAD");
        Assert.Equal("AUTO-0001", robot.CurrentWaferId);
        Assert.Equal(CommandAck.Ok, g.Execute("START", Recipe()).Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("PAUSE").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("RESUME").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("STEP").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("STOP").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("ESTOP").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("MAINT_BEGIN").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("MAINT_END").Ack);
        Assert.Equal(CommandAck.Ok, g.Execute("DIAGNOSTICS").Ack);
        Assert.Equal(EquipmentState.Idle, robot.State);
    }

    [Fact]
    public void Stepping_to_the_last_step_counts_a_completed_wafer()
    {
        var (g, _, store) = NewGateway();
        store.Submit("ONE", new RecipeContent(1, 0), "a", "x");
        store.Approve("ONE", 1, "b");
        g.Execute("INITIALIZE");
        g.Execute("LOAD");
        g.Execute("START", Recipe("ONE"));
        Assert.Contains("ok", g.Execute("STEP").Message);
        Assert.Equal(1, g.Snapshot().WafersCompleted);
    }

    [Fact]
    public void Interlocks_and_bad_parameters_map_to_acks()
    {
        var (g, _, store) = NewGateway();
        Assert.Equal(CommandAck.CannotPerformNow, g.Execute("UNLOAD").Ack);
        Assert.Equal(CommandAck.UnknownCommand, g.Execute("FLY").Ack);
        Assert.Equal(CommandAck.UnknownCommand, g.Execute(null!).Ack);
        Assert.Equal(CommandAck.InvalidParameter, g.Execute("RUN").Ack);
        Assert.Equal(CommandAck.InvalidParameter, g.Execute("START").Ack);
        Assert.Equal(CommandAck.InvalidParameter, g.Execute("RUN", Recipe("NOPE")).Ack);

        // A recipe that exists but is only pending approval must not run.
        store.Submit("DRAFT", new RecipeContent(2, 0), "alice", "new");
        var r = g.Execute("RUN", Recipe("DRAFT"));
        Assert.Equal(CommandAck.InvalidParameter, r.Ack);
        Assert.Contains("no approved", r.Message);
        Assert.Equal(0, g.Snapshot().CommandsExecuted);
    }

    [Fact]
    public void Failed_self_test_and_failed_run_are_reported_not_thrown()
    {
        var options = new EquipmentOptions { InitializationFailureRate = 0.5 };
        var robot = new WaferHandlingRobot(new Core.Random.ScriptedRandomSource(0.0), options);
        var g = new EquipmentCommandGateway(robot, RecipeSeed.CreateDefault(), new SensorSampler(options));
        Assert.Contains("Self-test failed", g.Execute("INITIALIZE").Message);

        var (g2, _, store) = NewGateway(new[] { 0.9, 0.0 });
        store.Submit("RISKY", new RecipeContent(3, 0.5), "a", "x");
        store.Approve("RISKY", 1, "b");
        g2.Execute("INITIALIZE");
        g2.Execute("LOAD");
        Assert.Contains("aborted", g2.Execute("RUN", Recipe("RISKY")).Message);
        Assert.Equal(0, g2.Snapshot().WafersCompleted);
    }

    [Fact]
    public void Gateway_and_handlers_guard_null_arguments()
    {
        var (g, robot, store) = NewGateway();
        var sampler = new SensorSampler(EquipmentOptions.Default);
        Assert.Throws<ArgumentNullException>(() => new EquipmentCommandGateway(null!, store, sampler));
        Assert.Throws<ArgumentNullException>(() => new EquipmentCommandGateway(robot, null!, sampler));
        Assert.Throws<ArgumentNullException>(() => new EquipmentCommandGateway(robot, store, null!));
        Assert.Throws<ArgumentNullException>(() => new GemEquipmentHandler(null!));
        Assert.Throws<ArgumentNullException>(() => new GemEquipmentHandler(g).Handle(null!));
        Assert.Throws<ArgumentNullException>(() => new GemEquipmentHandler(g).BuildEventReport(null!, 1));
        Assert.Throws<ArgumentNullException>(() => new EquipmentDataStore(null!, "x"));
        Assert.Throws<ArgumentNullException>(() => new SensorSampler(null!));
    }

    [Fact]
    public void Sensor_sampler_stays_within_jitter_and_does_not_touch_robot_randomness()
    {
        var sampler = new SensorSampler(EquipmentOptions.Default, new Core.Random.SystemRandomSource(3));
        for (var i = 0; i < 200; i++)
        {
            foreach (var (reading, profile) in sampler.Sample().Zip(sampler.Profiles))
            {
                Assert.InRange(reading.Value, profile.Nominal - profile.Jitter, profile.Nominal + profile.Jitter);
            }
        }
    }

    private static HsmsMessage Primary(byte s, byte f, SecsItem? body, bool wbit = true) => HsmsMessage.Data(s, f, wbit, 77, body);

    [Fact]
    public void S1F1_and_S1F13_reply_with_model_and_revision()
    {
        var gem = new GemEquipmentHandler(NewGateway().Gateway);
        var s1f2 = gem.Handle(Primary(1, 1, null))!;
        Assert.Equal("S1F2", s1f2.Name);
        Assert.Equal(77u, s1f2.SystemBytes);
        Assert.Equal(GemEquipmentHandler.ModelName, s1f2.Body!.Items[0].GetString());

        var s1f14 = gem.Handle(Primary(1, 13, SecsItem.L()))!;
        Assert.Equal(0, s1f14.Body!.Items[0].GetFirstByte());
        Assert.Null(gem.Handle(Primary(1, 1, null, wbit: false)));
    }

    [Fact]
    public void S1F3_returns_requested_status_variables()
    {
        var (g, _, _) = NewGateway();
        g.Execute("INITIALIZE");
        g.Execute("LOAD", new Dictionary<string, string> { ["WAFERID"] = "W9" });
        var gem = new GemEquipmentHandler(g);
        var req = SecsItem.L(SecsItem.U4(1), SecsItem.U4(2), SecsItem.U4(3), SecsItem.U4(4), SecsItem.U4(100), SecsItem.U4(999), SecsItem.A("bad"));
        var values = gem.Handle(Primary(1, 3, req))!.Body!.Items;

        Assert.Equal("Ready", values[0].GetString());
        Assert.True(values[1].GetBool());
        Assert.Equal("W9", values[2].GetString());
        Assert.Equal(0u, values[3].GetU4());
        Assert.InRange(values[4].GetF8(), 60, 70);
        Assert.Equal(SecsFormat.List, values[5].Format); // unknown SVID -> empty
        Assert.Equal(SecsFormat.List, values[6].Format); // malformed SVID -> empty
        Assert.Empty(gem.Handle(Primary(1, 3, null))!.Body!.Items);
    }

    [Fact]
    public void S2F41_host_command_maps_ack_to_HCACK()
    {
        var gem = new GemEquipmentHandler(NewGateway().Gateway);
        SecsItem Cmd(string rcmd, params (string, string)[] cps) =>
            SecsItem.L(SecsItem.A(rcmd), SecsItem.L(cps.Select(c => SecsItem.L(SecsItem.A(c.Item1), SecsItem.A(c.Item2))).ToArray()));
        byte Hcack(SecsItem body) => gem.Handle(Primary(2, 41, body))!.Body!.Items[0].GetFirstByte();

        Assert.Equal(0, Hcack(Cmd("INITIALIZE")));
        Assert.Equal(0, Hcack(Cmd("LOAD", ("WAFERID", "W1"))));
        Assert.Equal(0, Hcack(Cmd("RUN", ("RECIPEID", RecipeSeed.PlasmaEtch))));
        Assert.Equal(1, Hcack(Cmd("WARP")));
        Assert.Equal(2, Hcack(Cmd("LOAD", ("WAFERID", "W2"))));
        Assert.Equal(3, Hcack(Cmd("RUN", ("RECIPEID", "NOPE"))));
        Assert.Equal(3, Hcack(SecsItem.A("not a list")));
        Assert.Equal(3, Hcack(SecsItem.L(SecsItem.A("RUN"), SecsItem.L(SecsItem.A("flat")))));
    }

    [Fact]
    public void Unknown_messages_get_S9_replies_and_S6F12_gets_none()
    {
        var gem = new GemEquipmentHandler(NewGateway().Gateway);
        Assert.Equal("S9F5", gem.Handle(Primary(1, 99, null))!.Name);
        var s9f3 = gem.Handle(Primary(42, 1, null))!;
        Assert.Equal("S9F3", s9f3.Name);
        Assert.Equal(10, s9f3.Body!.Raw.Length);
        Assert.Null(gem.Handle(Primary(6, 12, SecsItem.B(0), wbit: false)));
    }

    [Fact]
    public void Event_report_has_dataid_ceid_and_state_report()
    {
        var gem = new GemEquipmentHandler(NewGateway().Gateway);
        var e = new EquipmentEvent(1005, "StateChange_Error", EquipmentState.Ready, EquipmentState.Error, null, DateTimeOffset.UnixEpoch);
        var first = gem.BuildEventReport(e, 1);
        var second = gem.BuildEventReport(e, 2);

        Assert.Equal("S6F11", first.Name);
        Assert.True(first.ReplyExpected);
        Assert.Equal(1u, first.Body!.Items[0].GetU4());
        Assert.Equal(2u, second.Body!.Items[0].GetU4());
        Assert.Equal(1005u, first.Body.Items[1].GetU4());
        var report = first.Body.Items[2].Items[0];
        Assert.Equal(GemEquipmentHandler.StateReportId, report.Items[0].GetU4());
        Assert.Equal("Error", report.Items[1].Items[1].GetString());
    }

    [Fact]
    public void Modbus_data_store_maps_registers_and_executes_commands()
    {
        var (g, robot, _) = NewGateway();
        var ds = new EquipmentDataStore(g, RecipeSeed.PlasmaEtch);

        ds.HoldingRegisters.WritePoints(ModbusRegisterMap.HrCommand, new ushort[] { 1 }); // INITIALIZE
        ds.HoldingRegisters.WritePoints(ModbusRegisterMap.HrCommand, new ushort[] { 2 }); // LOAD
        ds.HoldingRegisters.WritePoints(ModbusRegisterMap.HrCommand, new ushort[] { 4 }); // RUN
        Assert.Equal(new ushort[] { 4, 0, 3 }, ds.HoldingRegisters.ReadPoints(0, 3));

        var ir = ds.InputRegisters.ReadPoints(0, 13);
        Assert.Equal((ushort)EquipmentState.Ready, ir[ModbusRegisterMap.IrStateCode]);
        Assert.Equal(1, ir[ModbusRegisterMap.IrWaferPresent]);
        Assert.Equal(1, ir[ModbusRegisterMap.IrWafersCompleted]);
        Assert.Equal(3, ir[ModbusRegisterMap.IrCommandsExecuted]);
        Assert.Equal(0, ir[5]);
        Assert.InRange((short)ir[ModbusRegisterMap.IrSensorBase] / ModbusRegisterMap.SensorScale, 62, 68);

        var di = ds.CoilInputs.ReadPoints(0, 6);
        Assert.Equal(new[] { true, true, false, false, false, false }, di);

        ds.HoldingRegisters.WritePoints(ModbusRegisterMap.HrCommand, new ushort[] { 3 }); // UNLOAD
        ds.HoldingRegisters.WritePoints(ModbusRegisterMap.HrCommand, new ushort[] { 3 }); // UNLOAD again -> interlock
        Assert.Equal((ushort)CommandAck.CannotPerformNow, ds.HoldingRegisters.ReadPoints(ModbusRegisterMap.HrLastResult, 1)[0]);
        ds.HoldingRegisters.WritePoints(ModbusRegisterMap.HrCommand, new ushort[] { 999 });
        Assert.Equal((ushort)CommandAck.UnknownCommand, ds.HoldingRegisters.ReadPoints(ModbusRegisterMap.HrLastResult, 1)[0]);
        ds.HoldingRegisters.WritePoints(5, new ushort[] { 1 }); // unmapped: ignored
        Assert.Equal(0, ds.HoldingRegisters.ReadPoints(5, 1)[0]);

        ds.CoilDiscretes.WritePoints(ModbusRegisterMap.CoilEmergencyStop, new[] { false });
        Assert.Equal(EquipmentState.Ready, robot.State);
        ds.CoilDiscretes.WritePoints(ModbusRegisterMap.CoilEmergencyStop, new[] { true });
        Assert.Equal(EquipmentState.Error, robot.State);
        Assert.Equal(new[] { false }, ds.CoilDiscretes.ReadPoints(0, 1));
        Assert.True(ds.CoilInputs.ReadPoints(ModbusRegisterMap.DiFaulted, 1)[0]);
        ds.CoilDiscretes.WritePoints(5, new[] { true }); // unmapped coil: ignored

        ds.HoldingRegisters.WritePoints(0, new ushort[] { 7 });
        Assert.True(ds.CoilInputs.ReadPoints(ModbusRegisterMap.DiMaintenance, 1)[0]);
        Assert.Throws<NotSupportedException>(() => ds.CoilInputs.WritePoints(0, new[] { true }));
        Assert.Throws<NotSupportedException>(() => ds.InputRegisters.WritePoints(0, new ushort[] { 1 }));
    }

    [Fact]
    public void Running_and_sensor_scaling_bits()
    {
        var (g, _, _) = NewGateway();
        var ds = new EquipmentDataStore(g, RecipeSeed.PlasmaEtch);
        g.Execute("INITIALIZE");
        g.Execute("LOAD");
        g.Execute("START", Recipe());
        Assert.True(ds.CoilInputs.ReadPoints(ModbusRegisterMap.DiRunning, 1)[0]);
        Assert.Equal(short.MaxValue, ModbusRegisterMap.ScaleSensor(1e9));
        Assert.Equal(short.MinValue, ModbusRegisterMap.ScaleSensor(-1e9));
        Assert.Equal(-150, ModbusRegisterMap.ScaleSensor(-1.5));
    }
}

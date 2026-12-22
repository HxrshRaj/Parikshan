namespace EquipmentSimulator.Protocols.Modbus;

/// <summary>
/// The Modbus TCP register map (unit id 1). Addresses are zero-based protocol
/// addresses. Documented in docs/protocols.md; keep the two in step.
/// </summary>
public static class ModbusRegisterMap
{
    public const byte UnitId = 1;

    // Discrete inputs (FC02, read-only bits)
    public const ushort DiWaferPresent = 0, DiReady = 1, DiRunning = 2, DiFaulted = 3, DiMaintenance = 4;

    // Coils (FC01 read / FC05, FC15 write)
    public const ushort CoilEmergencyStop = 0; // writing 1 triggers an e-stop; always reads back 0

    // Input registers (FC04, read-only words)
    public const ushort IrStateCode = 0, IrWaferPresent = 1, IrWafersCompleted = 2, IrCommandsExecuted = 3;

    /// <summary>Sensor i is at IrSensorBase + i, as a signed 16-bit value scaled by <see cref="SensorScale"/>.</summary>
    public const ushort IrSensorBase = 10;

    public const double SensorScale = 100.0;

    // Holding registers (FC03 read / FC06, FC16 write)
    public const ushort HrCommand = 0, HrLastResult = 1, HrCommandSequence = 2;

    /// <summary>Command codes written to <see cref="HrCommand"/>.</summary>
    public static readonly IReadOnlyDictionary<ushort, string> Commands = new Dictionary<ushort, string>
    {
        [1] = "INITIALIZE",
        [2] = "LOAD",
        [3] = "UNLOAD",
        [4] = "RUN",
        [5] = "ESTOP",
        [6] = "DIAGNOSTICS",
        [7] = "MAINT_BEGIN",
        [8] = "MAINT_END",
        [9] = "STOP",
        [10] = "PAUSE",
        [11] = "RESUME"
    };

    public static short ScaleSensor(double value) =>
        (short)Math.Clamp(Math.Round(value * SensorScale), short.MinValue, short.MaxValue);
}

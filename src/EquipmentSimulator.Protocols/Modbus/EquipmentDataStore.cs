using EquipmentSimulator.Core;
using NModbus;

namespace EquipmentSimulator.Protocols.Modbus;

/// <summary>
/// An NModbus data store backed by the live equipment instead of a static
/// array: reads are computed from a fresh snapshot, and writes to the
/// command register or e-stop coil execute through the
/// <see cref="EquipmentCommandGateway"/> (so the same interlocks apply as for
/// every other protocol). Unmapped addresses read as zero.
/// </summary>
public sealed class EquipmentDataStore : ISlaveDataStore
{
    public EquipmentDataStore(EquipmentCommandGateway gateway, string runRecipeId)
    {
        ArgumentNullException.ThrowIfNull(gateway);
        var state = new CommandState(gateway, runRecipeId);
        CoilDiscretes = new CoilSource(state);
        CoilInputs = new DiscreteInputSource(gateway);
        HoldingRegisters = new HoldingSource(state);
        InputRegisters = new InputSource(gateway);
    }

    public IPointSource<bool> CoilDiscretes { get; }

    public IPointSource<bool> CoilInputs { get; }

    public IPointSource<ushort> HoldingRegisters { get; }

    public IPointSource<ushort> InputRegisters { get; }

    private sealed class CommandState
    {
        private readonly object _sync = new();

        public CommandState(EquipmentCommandGateway gateway, string recipeId)
        {
            Gateway = gateway;
            RecipeId = recipeId;
        }

        public EquipmentCommandGateway Gateway { get; }

        public string RecipeId { get; }

        public ushort LastCommand { get; private set; }

        public ushort LastResult { get; private set; }

        public ushort Sequence { get; private set; }

        public void Run(ushort code)
        {
            lock (_sync)
            {
                LastCommand = code;
                Sequence++;
                if (!ModbusRegisterMap.Commands.TryGetValue(code, out var name))
                {
                    LastResult = (ushort)CommandAck.UnknownCommand;
                    return;
                }

                var parameters = name == "RUN" ? new Dictionary<string, string> { ["RECIPEID"] = RecipeId } : null;
                LastResult = (ushort)Gateway.Execute(name, parameters).Ack;
            }
        }
    }

    private static T[] Map<T>(ushort start, ushort count, Func<ushort, T> read)
    {
        var points = new T[count];
        for (var i = 0; i < count; i++)
        {
            points[i] = read((ushort)(start + i));
        }

        return points;
    }

    private sealed class CoilSource : IPointSource<bool>
    {
        private readonly CommandState _state;

        public CoilSource(CommandState state) => _state = state;

        public bool[] ReadPoints(ushort startAddress, ushort numberOfPoints) => new bool[numberOfPoints];

        public void WritePoints(ushort startAddress, bool[] points)
        {
            var offset = ModbusRegisterMap.CoilEmergencyStop - startAddress;
            if (offset >= 0 && offset < points.Length && points[offset])
            {
                _state.Run(5);
            }
        }
    }

    private sealed class DiscreteInputSource : IPointSource<bool>
    {
        private readonly EquipmentCommandGateway _gateway;

        public DiscreteInputSource(EquipmentCommandGateway gateway) => _gateway = gateway;

        public bool[] ReadPoints(ushort startAddress, ushort numberOfPoints)
        {
            var s = _gateway.Snapshot();
            return Map(startAddress, numberOfPoints, a => a switch
            {
                ModbusRegisterMap.DiWaferPresent => s.WaferPresent,
                ModbusRegisterMap.DiReady => s.State == EquipmentState.Ready,
                ModbusRegisterMap.DiRunning => s.State == EquipmentState.Running,
                ModbusRegisterMap.DiFaulted => s.State == EquipmentState.Error,
                ModbusRegisterMap.DiMaintenance => s.State == EquipmentState.Maintenance,
                _ => false
            });
        }

        public void WritePoints(ushort startAddress, bool[] points) =>
            throw new NotSupportedException("Discrete inputs are read-only.");
    }

    private sealed class InputSource : IPointSource<ushort>
    {
        private readonly EquipmentCommandGateway _gateway;

        public InputSource(EquipmentCommandGateway gateway) => _gateway = gateway;

        public ushort[] ReadPoints(ushort startAddress, ushort numberOfPoints)
        {
            var s = _gateway.Snapshot();
            return Map(startAddress, numberOfPoints, a =>
            {
                if (a >= ModbusRegisterMap.IrSensorBase && a - ModbusRegisterMap.IrSensorBase < s.Sensors.Count)
                {
                    return unchecked((ushort)ModbusRegisterMap.ScaleSensor(s.Sensors[a - ModbusRegisterMap.IrSensorBase].Value));
                }

                return a switch
                {
                    ModbusRegisterMap.IrStateCode => (ushort)s.State,
                    ModbusRegisterMap.IrWaferPresent => (ushort)(s.WaferPresent ? 1 : 0),
                    ModbusRegisterMap.IrWafersCompleted => (ushort)Math.Min(s.WafersCompleted, ushort.MaxValue),
                    ModbusRegisterMap.IrCommandsExecuted => (ushort)Math.Min(s.CommandsExecuted, ushort.MaxValue),
                    _ => (ushort)0
                };
            });
        }

        public void WritePoints(ushort startAddress, ushort[] points) =>
            throw new NotSupportedException("Input registers are read-only.");
    }

    private sealed class HoldingSource : IPointSource<ushort>
    {
        private readonly CommandState _state;

        public HoldingSource(CommandState state) => _state = state;

        public ushort[] ReadPoints(ushort startAddress, ushort numberOfPoints) =>
            Map(startAddress, numberOfPoints, a => a switch
            {
                ModbusRegisterMap.HrCommand => _state.LastCommand,
                ModbusRegisterMap.HrLastResult => _state.LastResult,
                ModbusRegisterMap.HrCommandSequence => _state.Sequence,
                _ => (ushort)0
            });

        public void WritePoints(ushort startAddress, ushort[] points)
        {
            var offset = ModbusRegisterMap.HrCommand - startAddress;
            if (offset >= 0 && offset < points.Length)
            {
                _state.Run(points[offset]);
            }
        }
    }
}

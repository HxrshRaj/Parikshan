using EquipmentSimulator.Core;
using Opc.Ua;
using Opc.Ua.Server;

namespace EquipmentSimulator.Protocols.OpcUa;

/// <summary>
/// Builds the OPC UA address space for the simulated robot:
/// <c>Objects/WaferHandlingRobot</c> with read-only status and sensor
/// variables (refreshed on a timer, so subscriptions see data changes) and
/// methods that route through <see cref="EquipmentCommandGateway"/>.
/// Node ids are string ids in namespace <see cref="NamespaceUri"/>.
/// </summary>
public sealed class RobotNodeManager : CustomNodeManager2
{
    public const string NamespaceUri = "urn:parikshan:equipment-simulator";

    private readonly EquipmentCommandGateway _gateway;
    private readonly TimeSpan _refresh;
    private readonly Dictionary<string, BaseDataVariableState> _variables = new(StringComparer.Ordinal);
    private BaseObjectState? _robot;
    private Timer? _timer;

    public RobotNodeManager(IServerInternal server, ApplicationConfiguration configuration, EquipmentCommandGateway gateway, TimeSpan refresh)
        : base(server, configuration, NamespaceUri)
    {
        _gateway = gateway;
        _refresh = refresh;
        SystemContext.NodeIdFactory = this;
    }

    public override NodeId New(ISystemContext context, NodeState node) => node.NodeId;

    public override void CreateAddressSpace(IDictionary<NodeId, IList<IReference>> externalReferences)
    {
        lock (Lock)
        {
            if (!externalReferences.TryGetValue(ObjectIds.ObjectsFolder, out var references))
            {
                references = new List<IReference>();
                externalReferences[ObjectIds.ObjectsFolder] = references;
            }

            _robot = new BaseObjectState(null)
            {
                SymbolicName = "WaferHandlingRobot",
                NodeId = new NodeId("Robot", NamespaceIndex),
                BrowseName = new QualifiedName("WaferHandlingRobot", NamespaceIndex),
                DisplayName = new LocalizedText("WaferHandlingRobot"),
                Description = new LocalizedText("Simulated wafer-handling robot (Parikshan). Not a physical tool."),
                TypeDefinitionId = ObjectTypeIds.BaseObjectType,
                ReferenceTypeId = ReferenceTypeIds.Organizes,
                EventNotifier = EventNotifiers.None
            };
            _robot.AddReference(ReferenceTypeIds.Organizes, true, ObjectIds.ObjectsFolder);
            references.Add(new NodeStateReference(ReferenceTypeIds.Organizes, false, _robot.NodeId));

            AddVariable("State", DataTypeIds.String, string.Empty);
            AddVariable("StateCode", DataTypeIds.Int32, 0);
            AddVariable("WaferPresent", DataTypeIds.Boolean, false);
            AddVariable("CurrentWaferId", DataTypeIds.String, string.Empty);
            AddVariable("WafersCompleted", DataTypeIds.Int32, 0);
            AddVariable("CommandsExecuted", DataTypeIds.Int32, 0);
            foreach (var sensor in _gateway.Snapshot().Sensors)
            {
                AddVariable($"Sensors.{sensor.Name}", DataTypeIds.Double, 0.0);
            }

            AddMethod("ExecuteCommand", new[] { Arg("Command", DataTypeIds.String), Arg("Argument", DataTypeIds.String) }, args =>
            {
                var command = args[0] as string ?? string.Empty;
                var argument = args[1] as string;
                var p = string.IsNullOrEmpty(argument) ? null : new Dictionary<string, string> { [command.Equals("RUN", StringComparison.OrdinalIgnoreCase) || command.Equals("START", StringComparison.OrdinalIgnoreCase) ? "RECIPEID" : "WAFERID"] = argument };
                return _gateway.Execute(command, p);
            });
            AddMethod("Initialize", Array.Empty<Argument>(), _ => _gateway.Execute("INITIALIZE"));
            AddMethod("LoadWafer", new[] { Arg("WaferId", DataTypeIds.String) }, a => _gateway.Execute("LOAD", new Dictionary<string, string> { ["WAFERID"] = a[0] as string ?? string.Empty }));
            AddMethod("UnloadWafer", Array.Empty<Argument>(), _ => _gateway.Execute("UNLOAD"));
            AddMethod("RunRecipe", new[] { Arg("RecipeId", DataTypeIds.String) }, a => _gateway.Execute("RUN", new Dictionary<string, string> { ["RECIPEID"] = a[0] as string ?? string.Empty }));
            AddMethod("EmergencyStop", Array.Empty<Argument>(), _ => _gateway.Execute("ESTOP"));

            Refresh();
            AddPredefinedNode(SystemContext, _robot);

            // Commands from Modbus or SECS change state without going through OPC UA;
            // refresh on every command so a read right after one is never stale. The
            // timer still covers changes made outside the gateway (REST) and sensor drift.
            _gateway.CommandExecuted += OnCommandExecuted;
            _timer = new Timer(_ => Refresh(), null, _refresh, _refresh);
        }
    }

    /// <summary>Copies a fresh gateway snapshot into the variables and notifies subscribers.</summary>
    public void Refresh()
    {
        var s = _gateway.Snapshot();
        lock (Lock)
        {
            if (_robot is null)
            {
                return;
            }

            var now = DateTime.UtcNow;
            Set("State", s.State.ToString(), now);
            Set("StateCode", (int)s.State, now);
            Set("WaferPresent", s.WaferPresent, now);
            Set("CurrentWaferId", s.WaferId ?? string.Empty, now);
            Set("WafersCompleted", s.WafersCompleted, now);
            Set("CommandsExecuted", s.CommandsExecuted, now);
            foreach (var reading in s.Sensors)
            {
                Set($"Sensors.{reading.Name}", reading.Value, now);
            }

            _robot.ClearChangeMasks(SystemContext, true);
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _gateway.CommandExecuted -= OnCommandExecuted;
            _timer?.Dispose();
            _timer = null;
        }

        base.Dispose(disposing);
    }

    private void OnCommandExecuted(CommandResult _) => Refresh();

    private void Set(string name, object value, DateTime now)
    {
        var v = _variables[name];
        v.Value = value;
        v.Timestamp = now;
        v.StatusCode = StatusCodes.Good;
    }

    private void AddVariable(string name, NodeId dataType, object initial)
    {
        var v = new BaseDataVariableState(_robot)
        {
            SymbolicName = name,
            NodeId = new NodeId($"Robot.{name}", NamespaceIndex),
            BrowseName = new QualifiedName(name, NamespaceIndex),
            DisplayName = new LocalizedText(name),
            TypeDefinitionId = VariableTypeIds.BaseDataVariableType,
            ReferenceTypeId = ReferenceTypeIds.HasComponent,
            DataType = dataType,
            ValueRank = ValueRanks.Scalar,
            AccessLevel = AccessLevels.CurrentRead,
            UserAccessLevel = AccessLevels.CurrentRead,
            Value = initial,
            StatusCode = StatusCodes.Good,
            Timestamp = DateTime.UtcNow
        };
        _robot!.AddChild(v);
        _variables[name] = v;
    }

    private void AddMethod(string name, Argument[] inputs, Func<IList<object>, CommandResult> handler)
    {
        var m = new MethodState(_robot)
        {
            SymbolicName = name,
            NodeId = new NodeId($"Robot.{name}", NamespaceIndex),
            BrowseName = new QualifiedName(name, NamespaceIndex),
            DisplayName = new LocalizedText(name),
            ReferenceTypeId = ReferenceTypeIds.HasComponent,
            Executable = true,
            UserExecutable = true
        };

        if (inputs.Length > 0)
        {
            m.InputArguments = ArgumentProperty(m, name, BrowseNames.InputArguments, inputs);
        }

        m.OutputArguments = ArgumentProperty(m, name, BrowseNames.OutputArguments, new[] { Arg("Ack", DataTypeIds.UInt32), Arg("Message", DataTypeIds.String) });
        m.OnCallMethod = (context, method, inputArguments, outputArguments) =>
        {
            var result = handler(inputArguments);
            outputArguments[0] = (uint)result.Ack;
            outputArguments[1] = result.Message;
            return ServiceResult.Good;
        };
        _robot!.AddChild(m);
    }

    private PropertyState<Argument[]> ArgumentProperty(MethodState method, string methodName, string browseName, Argument[] args) => new(method)
    {
        NodeId = new NodeId($"Robot.{methodName}.{browseName}", NamespaceIndex),
        BrowseName = browseName,
        DisplayName = new LocalizedText(browseName),
        TypeDefinitionId = VariableTypeIds.PropertyType,
        ReferenceTypeId = ReferenceTypeIds.HasProperty,
        DataType = DataTypeIds.Argument,
        ValueRank = ValueRanks.OneDimension,
        ArrayDimensions = new ReadOnlyList<uint>(new List<uint> { (uint)args.Length }),
        Value = args
    };

    private static Argument Arg(string name, NodeId dataType) => new()
    {
        Name = name,
        DataType = dataType,
        ValueRank = ValueRanks.Scalar,
        Description = new LocalizedText(name)
    };
}

using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Recipes;

namespace EquipmentSimulator.Protocols;

/// <summary>Outcome of a remote command, shared by OPC UA, Modbus and SECS/GEM.</summary>
public enum CommandAck
{
    /// <summary>Executed.</summary>
    Ok = 0,

    /// <summary>The command name or code is not recognised.</summary>
    UnknownCommand = 1,

    /// <summary>The equipment refused it in its current state (an interlock).</summary>
    CannotPerformNow = 2,

    /// <summary>A parameter was missing or invalid (for example an unapproved recipe).</summary>
    InvalidParameter = 3
}

public sealed record CommandResult(CommandAck Ack, string Message);

/// <summary>A collection event raised when a remote command changes equipment state.</summary>
public sealed record EquipmentEvent(uint CollectionEventId, string Name, EquipmentState FromState, EquipmentState ToState, string? WaferId, DateTimeOffset TimestampUtc);

/// <summary>A point-in-time view of everything the protocols publish as tags.</summary>
public sealed record EquipmentSnapshot(EquipmentState State, bool WaferPresent, string? WaferId, IReadOnlyList<SensorReading> Sensors, int WafersCompleted, int CommandsExecuted);

/// <summary>
/// The single command path used by every industrial protocol adapter, so an
/// OPC UA method call, a Modbus register write and a SECS S2F41 remote command
/// all hit the same interlocks. Recipes only run if they have an approved,
/// active version in the <see cref="RecipeStore"/> (change control is enforced
/// at the equipment boundary, not trusted to the host).
/// </summary>
public sealed class EquipmentCommandGateway
{
    /// <summary>CEIDs reported through SECS S6F11. One per state the tool can enter.</summary>
    public static readonly IReadOnlyDictionary<EquipmentState, uint> StateEventIds = new Dictionary<EquipmentState, uint>
    {
        [EquipmentState.Idle] = 1000,
        [EquipmentState.Initializing] = 1001,
        [EquipmentState.Ready] = 1002,
        [EquipmentState.Running] = 1003,
        [EquipmentState.Paused] = 1004,
        [EquipmentState.Error] = 1005,
        [EquipmentState.Maintenance] = 1006
    };

    public static readonly IReadOnlyList<string> CommandNames = new[]
    {
        "INITIALIZE", "LOAD", "UNLOAD", "RUN", "START", "STEP", "PAUSE", "RESUME", "STOP", "ESTOP", "DIAGNOSTICS", "MAINT_BEGIN", "MAINT_END"
    };

    private readonly object _sync = new();
    private readonly WaferHandlingRobot _robot;
    private readonly RecipeStore _recipes;
    private readonly SensorSampler _sensors;
    private int _wafersCompleted;
    private int _commandsExecuted;
    private int _autoWaferSeq;

    public EquipmentCommandGateway(WaferHandlingRobot robot, RecipeStore recipes, SensorSampler sensors)
    {
        _robot = robot ?? throw new ArgumentNullException(nameof(robot));
        _recipes = recipes ?? throw new ArgumentNullException(nameof(recipes));
        _sensors = sensors ?? throw new ArgumentNullException(nameof(sensors));
    }

    /// <summary>Raised after a command changes state. Handlers run on the caller's thread, outside the gateway lock.</summary>
    public event Action<EquipmentEvent>? EventRaised;

    /// <summary>
    /// Raised after every command, whatever the outcome, so tag publishers (OPC UA)
    /// can refresh immediately instead of waiting for their next poll.
    /// </summary>
    public event Action<CommandResult>? CommandExecuted;

    public EquipmentSnapshot Snapshot()
    {
        lock (_sync)
        {
            return new EquipmentSnapshot(_robot.State, _robot.WaferPresent, _robot.CurrentWaferId, _sensors.Sample(), _wafersCompleted, _commandsExecuted);
        }
    }

    /// <summary>Executes a named command. Parameter keys are case-insensitive (WAFERID, RECIPEID).</summary>
    public CommandResult Execute(string command, IReadOnlyDictionary<string, string>? parameters = null)
    {
        var p = new Dictionary<string, string>(parameters ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        EquipmentState before;
        EquipmentState after;
        CommandResult result;

        lock (_sync)
        {
            before = _robot.State;
            result = Dispatch((command ?? string.Empty).Trim().ToUpperInvariant(), p);
            after = _robot.State;
            if (result.Ack == CommandAck.Ok)
            {
                _commandsExecuted++;
            }
        }

        CommandExecuted?.Invoke(result);
        if (before != after)
        {
            EventRaised?.Invoke(new EquipmentEvent(StateEventIds[after], $"StateChange_{after}", before, after, _robot.CurrentWaferId, DateTimeOffset.UtcNow));
        }

        return result;
    }

    private CommandResult Dispatch(string command, Dictionary<string, string> p)
    {
        try
        {
            switch (command)
            {
                case "INITIALIZE":
                    _robot.Initialize();
                    return _robot.State == EquipmentState.Ready
                        ? Ok("Self-test passed")
                        : new CommandResult(CommandAck.Ok, "Self-test failed; equipment is in Error");
                case "LOAD":
                    var waferId = p.TryGetValue("WAFERID", out var w) && !string.IsNullOrWhiteSpace(w) ? w : $"AUTO-{++_autoWaferSeq:D4}";
                    _robot.LoadWafer(waferId);
                    return Ok($"Wafer {waferId} loaded");
                case "UNLOAD":
                    _robot.UnloadWafer();
                    return Ok("Wafer unloaded");
                case "RUN":
                    var recipe = ResolveRecipe(p, out var error);
                    if (recipe is null)
                    {
                        return error!;
                    }

                    var outcome = _robot.RunProcessToCompletion(recipe.ToProcessRecipe());
                    _recipes.RecordRun(recipe.RecipeId, "equipment-host", $"completed={outcome.Completed} steps={outcome.StepsCompleted}");
                    if (outcome.Completed)
                    {
                        _wafersCompleted++;
                        return Ok($"{recipe.RecipeId} v{recipe.Version} completed {outcome.StepsCompleted} steps");
                    }

                    return new CommandResult(CommandAck.Ok, $"{recipe.RecipeId} v{recipe.Version} aborted: {outcome.FailureReason}");
                case "START":
                    var r = ResolveRecipe(p, out var startError);
                    if (r is null)
                    {
                        return startError!;
                    }

                    _robot.StartProcess(r.ToProcessRecipe());
                    _recipes.RecordRun(r.RecipeId, "equipment-host", "started (stepwise)");
                    return Ok($"{r.RecipeId} v{r.Version} started");
                case "STEP":
                    var step = _robot.ExecuteNextStep();
                    if (step.Success && _robot.State == EquipmentState.Ready)
                    {
                        _wafersCompleted++;
                    }

                    return Ok($"Step {step.StepNumber} {(step.Success ? "ok" : "failed")}");
                case "PAUSE":
                    _robot.Pause();
                    return Ok("Paused");
                case "RESUME":
                    _robot.Resume();
                    return Ok("Resumed");
                case "STOP":
                    _robot.StopProcess();
                    return Ok("Stopped");
                case "ESTOP":
                    _robot.EmergencyStop();
                    return Ok("Emergency stop");
                case "DIAGNOSTICS":
                    var d = _robot.RunDiagnostics();
                    return Ok(d.Passed ? "Diagnostics passed" : "Diagnostics failed");
                case "MAINT_BEGIN":
                    _robot.BeginMaintenance();
                    return Ok("Maintenance started");
                case "MAINT_END":
                    _robot.CompleteMaintenance();
                    return Ok("Maintenance completed");
                default:
                    return new CommandResult(CommandAck.UnknownCommand, $"Unknown command '{command}'");
            }
        }
        catch (EquipmentPreconditionException ex)
        {
            return new CommandResult(CommandAck.CannotPerformNow, ex.Message);
        }
        catch (ArgumentException ex)
        {
            return new CommandResult(CommandAck.InvalidParameter, ex.Message);
        }
    }

    private RecipeVersion? ResolveRecipe(Dictionary<string, string> p, out CommandResult? error)
    {
        error = null;
        if (!p.TryGetValue("RECIPEID", out var id) || string.IsNullOrWhiteSpace(id))
        {
            error = new CommandResult(CommandAck.InvalidParameter, "RECIPEID parameter is required");
            return null;
        }

        var active = _recipes.RecipeIds.Contains(id) ? _recipes.GetActive(id) : null;
        if (active is null)
        {
            error = new CommandResult(CommandAck.InvalidParameter, $"Recipe '{id}' has no approved, active version");
        }

        return active;
    }

    private static CommandResult Ok(string message) => new(CommandAck.Ok, message);
}

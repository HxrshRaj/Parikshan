using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Logging;
using EquipmentSimulator.Core.Process;
using EquipmentSimulator.Core.Random;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace EquipmentSimulator.Core;

/// <summary>
/// Simulates a single-wafer front-end robotic handler of the kind used to
/// move wafers between a cassette/load port and a process chamber. Owns the
/// equipment's state machine, its wafer-presence tracking, and its
/// structured operation/transition log. All public operations are
/// thread-safe (serialized via an internal lock), mirroring the fact that a
/// real equipment controller processes one command at a time.
/// </summary>
public sealed class WaferHandlingRobot
{
    private readonly object _sync = new();
    private readonly IRandomSource _randomSource;
    private readonly EquipmentOptions _options;
    private readonly ILogger<WaferHandlingRobot> _logger;
    private readonly List<EquipmentLogEntry> _log = new();

    private ProcessRecipe? _activeRecipe;
    private int _currentStepIndex;

    public WaferHandlingRobot(
        IRandomSource? randomSource = null,
        EquipmentOptions? options = null,
        ILogger<WaferHandlingRobot>? logger = null)
    {
        _options = options ?? EquipmentOptions.Default;
        if (_options.SensorProfiles.Count == 0)
        {
            // Without this guard, RunDiagnostics() would vacuously report Passed=true
            // (LINQ .All() on an empty sequence is true) for equipment with no sensors
            // configured, letting an operator believe a self-test ran and passed when
            // nothing was actually checked. See docs/bugs-found.md.
            throw new ArgumentException("EquipmentOptions.SensorProfiles must contain at least one sensor.", nameof(options));
        }

        _randomSource = randomSource ?? new SystemRandomSource();
        _logger = logger ?? NullLogger<WaferHandlingRobot>.Instance;
    }

    public EquipmentState State { get; private set; } = EquipmentState.Idle;

    public bool WaferPresent { get; private set; }

    public string? CurrentWaferId { get; private set; }

    /// <summary>Snapshot of every transition and operation recorded so far, oldest first.</summary>
    public IReadOnlyList<EquipmentLogEntry> GetLog()
    {
        lock (_sync)
        {
            return _log.ToList();
        }
    }

    // ----- Operations -----------------------------------------------------

    /// <summary>
    /// Begins power-on self-test. Idle -> Initializing. Split from
    /// <see cref="CompleteInitialize"/> so the equipment genuinely sits in
    /// the Initializing state between the two calls - a caller (or an
    /// operator) can interleave an <see cref="EmergencyStop"/> there, which
    /// a single synchronous Initialize() call could never allow since no
    /// other operation could run while it held the equipment lock.
    /// </summary>
    public void BeginInitialize()
    {
        lock (_sync)
        {
            EnsureState(nameof(BeginInitialize), EquipmentState.Idle);
            TransitionTo(EquipmentState.Initializing, "Initialize requested");
        }
    }

    /// <summary>Runs the self-test and resolves Initializing -> (Ready | Error). Requires Initializing state.</summary>
    public void CompleteInitialize()
    {
        lock (_sync)
        {
            EnsureState(nameof(CompleteInitialize), EquipmentState.Initializing);

            var selfTestFailed = _randomSource.NextDouble() < _options.InitializationFailureRate;
            if (selfTestFailed)
            {
                TransitionTo(EquipmentState.Error, "Power-on self-test failed");
            }
            else
            {
                TransitionTo(EquipmentState.Ready, "Power-on self-test passed");
            }
        }
    }

    /// <summary>Convenience wrapper that runs the full Idle -> Initializing -> (Ready | Error) sequence in one call.</summary>
    public void Initialize()
    {
        lock (_sync)
        {
            BeginInitialize();
            CompleteInitialize();
        }
    }

    /// <summary>Loads a wafer into the handler. Requires Ready state and no wafer already present.</summary>
    public void LoadWafer(string waferId)
    {
        if (string.IsNullOrWhiteSpace(waferId))
        {
            throw new ArgumentException("Wafer ID must not be empty.", nameof(waferId));
        }

        lock (_sync)
        {
            EnsureState(nameof(LoadWafer), EquipmentState.Ready);
            EnsurePrecondition(!WaferPresent, nameof(LoadWafer), "a wafer is already loaded");

            WaferPresent = true;
            CurrentWaferId = waferId;
            LogOperation($"Wafer '{waferId}' loaded", success: true);
        }
    }

    /// <summary>Removes the currently loaded wafer. Requires Ready state and a wafer present.</summary>
    public void UnloadWafer()
    {
        lock (_sync)
        {
            EnsureState(nameof(UnloadWafer), EquipmentState.Ready);
            EnsurePrecondition(WaferPresent, nameof(UnloadWafer), "no wafer is loaded");

            var waferId = CurrentWaferId;
            WaferPresent = false;
            CurrentWaferId = null;
            LogOperation($"Wafer '{waferId}' unloaded", success: true);
        }
    }

    /// <summary>Begins executing a process recipe. Requires Ready state and a wafer present.</summary>
    public void StartProcess(ProcessRecipe recipe)
    {
        ArgumentNullException.ThrowIfNull(recipe);

        lock (_sync)
        {
            EnsureState(nameof(StartProcess), EquipmentState.Ready);
            EnsurePrecondition(WaferPresent, nameof(StartProcess), "no wafer is loaded");

            _activeRecipe = recipe;
            _currentStepIndex = 0;
            TransitionTo(EquipmentState.Running, $"Process '{recipe.RecipeId}' started ({recipe.StepCount} step(s))");
        }
    }

    /// <summary>
    /// Executes the next step of the active recipe. On a simulated transient
    /// failure the equipment transitions to Error and the run is abandoned.
    /// On success of the final step the equipment returns to Ready.
    /// Requires Running state.
    /// </summary>
    public ProcessStepResult ExecuteNextStep()
    {
        lock (_sync)
        {
            EnsureState(nameof(ExecuteNextStep), EquipmentState.Running);

            var recipe = _activeRecipe
                ?? throw new InvalidOperationException("Equipment is Running but has no active recipe; this indicates an internal defect.");

            _currentStepIndex++;
            var timestamp = DateTimeOffset.UtcNow;
            var stepFailed = _randomSource.NextDouble() < recipe.StepFailureRate;

            if (stepFailed)
            {
                LogOperation($"Process step {_currentStepIndex}/{recipe.StepCount} of '{recipe.RecipeId}' failed", success: false);
                TransitionTo(EquipmentState.Error, $"Transient failure at step {_currentStepIndex} of recipe '{recipe.RecipeId}'");
                return new ProcessStepResult(_currentStepIndex, false, timestamp);
            }

            LogOperation($"Process step {_currentStepIndex}/{recipe.StepCount} of '{recipe.RecipeId}' succeeded", success: true);

            if (_currentStepIndex >= recipe.StepCount)
            {
                _activeRecipe = null;
                TransitionTo(EquipmentState.Ready, $"Process '{recipe.RecipeId}' completed successfully");
            }

            return new ProcessStepResult(_currentStepIndex, true, timestamp);
        }
    }

    /// <summary>Runs the given recipe to completion or first failure, driving ExecuteNextStep() in a loop.</summary>
    public ProcessOutcome RunProcessToCompletion(ProcessRecipe recipe)
    {
        StartProcess(recipe);

        while (true)
        {
            var step = ExecuteNextStep();
            if (!step.Success)
            {
                return new ProcessOutcome(Completed: false, StepsCompleted: step.StepNumber - 1, FailureReason: $"Step {step.StepNumber} failed");
            }

            if (State != EquipmentState.Running)
            {
                return new ProcessOutcome(Completed: true, StepsCompleted: step.StepNumber, FailureReason: null);
            }
        }
    }

    /// <summary>Pauses an in-progress process. Requires Running state.</summary>
    public void Pause()
    {
        lock (_sync)
        {
            EnsureState(nameof(Pause), EquipmentState.Running);
            TransitionTo(EquipmentState.Paused, "Process paused by operator");
        }
    }

    /// <summary>Resumes a paused process. Requires Paused state.</summary>
    public void Resume()
    {
        lock (_sync)
        {
            EnsureState(nameof(Resume), EquipmentState.Paused);
            TransitionTo(EquipmentState.Running, "Process resumed by operator");
        }
    }

    /// <summary>Aborts the active process and returns to Ready. Requires Running or Paused state.</summary>
    public void StopProcess()
    {
        lock (_sync)
        {
            EnsureState(nameof(StopProcess), EquipmentState.Running, EquipmentState.Paused);

            var recipeId = _activeRecipe?.RecipeId ?? "(unknown)";
            _activeRecipe = null;
            _currentStepIndex = 0;
            LogOperation($"Process '{recipeId}' stopped by operator before completion", success: true);
            TransitionTo(EquipmentState.Ready, $"Process '{recipeId}' stopped by operator");
        }
    }

    /// <summary>
    /// Runs a self-test diagnostic cycle, sampling every configured sensor.
    /// If any reading is out of range, the equipment transitions to Error.
    /// Requires Idle or Ready state (diagnostics do not run mid-process).
    /// </summary>
    public DiagnosticsResult RunDiagnostics()
    {
        lock (_sync)
        {
            EnsureState(nameof(RunDiagnostics), EquipmentState.Idle, EquipmentState.Ready);

            var readings = new List<SensorReading>(_options.SensorProfiles.Count);
            foreach (var profile in _options.SensorProfiles)
            {
                var jitter = (_randomSource.NextDouble() * 2.0 - 1.0) * profile.Jitter;
                var value = profile.Nominal + jitter;
                readings.Add(new SensorReading(profile.Name, value, profile.MinValid, profile.MaxValid));
            }

            var passed = readings.All(r => r.IsWithinRange);
            var result = new DiagnosticsResult(passed, readings, DateTimeOffset.UtcNow);

            var summary = string.Join(", ", readings.Select(r => $"{r.Name}={r.Value:F3}{(r.IsWithinRange ? string.Empty : " OUT-OF-RANGE")}"));
            LogOperation($"Diagnostics {(passed ? "passed" : "failed")}: {summary}", success: passed);

            if (!passed)
            {
                TransitionTo(EquipmentState.Error, "Diagnostics detected out-of-range sensor reading(s)");
            }

            return result;
        }
    }

    /// <summary>Takes the equipment offline for maintenance. Requires Idle or Error state.</summary>
    public void BeginMaintenance()
    {
        lock (_sync)
        {
            EnsureState(nameof(BeginMaintenance), EquipmentState.Idle, EquipmentState.Error);
            TransitionTo(EquipmentState.Maintenance, "Maintenance started");
        }
    }

    /// <summary>Returns the equipment to service after maintenance. Requires Maintenance state.</summary>
    public void CompleteMaintenance()
    {
        lock (_sync)
        {
            EnsureState(nameof(CompleteMaintenance), EquipmentState.Maintenance);

            if (WaferPresent)
            {
                LogOperation($"Wafer '{CurrentWaferId}' cleared during maintenance close-out", success: true);
                WaferPresent = false;
                CurrentWaferId = null;
            }

            TransitionTo(EquipmentState.Idle, "Maintenance completed");
        }
    }

    /// <summary>
    /// Immediately halts the equipment from any active state, e.g. an
    /// operator-triggered e-stop. Requires Initializing, Ready, Running, or
    /// Paused state.
    /// </summary>
    public void EmergencyStop()
    {
        lock (_sync)
        {
            EnsureState(
                nameof(EmergencyStop),
                EquipmentState.Initializing,
                EquipmentState.Ready,
                EquipmentState.Running,
                EquipmentState.Paused);

            _activeRecipe = null;
            _currentStepIndex = 0;
            TransitionTo(EquipmentState.Error, "Emergency stop triggered");
        }
    }

    // ----- Internal helpers -------------------------------------------------

    private void EnsureState(string operationName, params EquipmentState[] allowedStates)
    {
        if (Array.IndexOf(allowedStates, State) >= 0)
        {
            return;
        }

        var allowedList = string.Join(", ", allowedStates);
        var message = $"{operationName} rejected: requires state in [{allowedList}], but current state is {State}.";
        LogOperation(message, success: false);
        _logger.LogWarning(
            "{Operation} rejected: current state {CurrentState} not in [{AllowedStates}]",
            operationName, State, allowedList);
        throw new EquipmentPreconditionException(message);
    }

    private void EnsurePrecondition(bool condition, string operationName, string failureReason)
    {
        if (condition)
        {
            return;
        }

        var message = $"{operationName} rejected: {failureReason} (current state: {State}).";
        LogOperation(message, success: false);
        _logger.LogWarning("{Operation} rejected: {Reason}", operationName, failureReason);
        throw new EquipmentPreconditionException(message);
    }

    private void TransitionTo(EquipmentState newState, string reason)
    {
        if (!StateTransitionTable.IsValid(State, newState))
        {
            _logger.LogError("Blocked illegal transition attempt {From} -> {To}: {Reason}", State, newState, reason);
            throw new InvalidStateTransitionException(State, newState);
        }

        var previous = State;
        State = newState;

        _log.Add(new EquipmentLogEntry(
            DateTimeOffset.UtcNow,
            EquipmentLogEventType.Transition,
            previous,
            newState,
            reason,
            Success: true));

        _logger.LogInformation("State transition {From} -> {To}: {Reason}", previous, newState, reason);
    }

    private void LogOperation(string description, bool success)
    {
        _log.Add(new EquipmentLogEntry(
            DateTimeOffset.UtcNow,
            EquipmentLogEventType.Operation,
            State,
            State,
            description,
            success));
    }
}

namespace EquipmentSimulator.Core.Process;

/// <summary>Result of executing a single step of the active recipe.</summary>
public sealed record ProcessStepResult(int StepNumber, bool Success, DateTimeOffset TimestampUtc);

/// <summary>Final outcome of a process run, whether it completed or aborted on a failed step.</summary>
public sealed record ProcessOutcome(bool Completed, int StepsCompleted, string? FailureReason);

using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Logging;

namespace EquipmentSimulator.Api.Contracts;

public sealed record EquipmentStatusResponse(string State, bool WaferPresent, string? CurrentWaferId)
{
    public static EquipmentStatusResponse From(WaferHandlingRobot robot) =>
        new(robot.State.ToString(), robot.WaferPresent, robot.CurrentWaferId);
}

public sealed record ErrorResponse(string Error);

public sealed record LogEntryResponse(DateTimeOffset TimestampUtc, string EventType, string FromState, string ToState, string Description, bool Success)
{
    public static LogEntryResponse From(EquipmentLogEntry entry) => new(
        entry.TimestampUtc,
        entry.EventType.ToString(),
        entry.FromState.ToString(),
        entry.ToState.ToString(),
        entry.Description,
        entry.Success);
}

public sealed record SensorReadingResponse(string Name, double Value, double MinValid, double MaxValid, bool IsWithinRange)
{
    public static SensorReadingResponse From(SensorReading reading) => new(
        reading.Name, reading.Value, reading.MinValid, reading.MaxValid, reading.IsWithinRange);
}

public sealed record DiagnosticsResponse(bool Passed, IReadOnlyList<SensorReadingResponse> Readings, DateTimeOffset TimestampUtc)
{
    public static DiagnosticsResponse From(DiagnosticsResult result) => new(
        result.Passed, result.Readings.Select(SensorReadingResponse.From).ToList(), result.TimestampUtc);
}

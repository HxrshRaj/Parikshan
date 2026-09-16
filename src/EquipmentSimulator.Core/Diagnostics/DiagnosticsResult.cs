namespace EquipmentSimulator.Core.Diagnostics;

/// <summary>Outcome of a single RunDiagnostics() self-test cycle.</summary>
public sealed record DiagnosticsResult(bool Passed, IReadOnlyList<SensorReading> Readings, DateTimeOffset TimestampUtc);

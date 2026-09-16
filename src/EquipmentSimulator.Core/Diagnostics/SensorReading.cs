namespace EquipmentSimulator.Core.Diagnostics;

/// <summary>A single simulated sensor reading captured during a diagnostics cycle.</summary>
public sealed record SensorReading(string Name, double Value, double MinValid, double MaxValid)
{
    public bool IsWithinRange => Value >= MinValid && Value <= MaxValid;
}

using EquipmentSimulator.Core.Diagnostics;

namespace EquipmentSimulator.Core;

/// <summary>
/// Tunable parameters for a <see cref="WaferHandlingRobot"/> instance:
/// how often power-on self-test fails, and the sensor profiles diagnostics
/// cycles read from. Kept separate from the robot itself so a test or a
/// caller can dial in specific failure behavior without subclassing.
/// </summary>
public sealed class EquipmentOptions
{
    public double InitializationFailureRate { get; init; } = 0.02;

    public IReadOnlyList<SensorProfile> SensorProfiles { get; init; } = DefaultSensorProfiles;

    // Declared before Default: static field initializers run in textual declaration
    // order, and Default's own initializer (`new EquipmentOptions()`) reads
    // DefaultSensorProfiles via the SensorProfiles property default above. If this
    // field were declared after Default, Default.SensorProfiles would silently
    // capture null instead of the seed data - caught by RunDiagnostics() throwing
    // NullReferenceException the moment a caller iterated it. See docs/bugs-found.md.
    private static readonly IReadOnlyList<SensorProfile> DefaultSensorProfiles = new[]
    {
        new SensorProfile("ChamberTemperatureC", nominal: 65.0, jitter: 3.0, minValid: 55.0, maxValid: 75.0),
        new SensorProfile("ChamberPressureTorr", nominal: 1.20, jitter: 0.15, minValid: 0.80, maxValid: 1.60),
        new SensorProfile("ArmVibrationMm", nominal: 0.05, jitter: 0.04, minValid: 0.00, maxValid: 0.15)
    };

    public static EquipmentOptions Default { get; } = new();
}

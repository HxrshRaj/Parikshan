namespace EquipmentSimulator.Core.Diagnostics;

/// <summary>
/// Configuration for one simulated sensor: the value it hovers around, how
/// much it jitters per reading, and the range that counts as "in spec".
/// Jitter can exceed the valid band on purpose so diagnostics will
/// occasionally (realistically) detect an out-of-range condition.
/// </summary>
public sealed record SensorProfile
{
    public string Name { get; }
    public double Nominal { get; }
    public double Jitter { get; }
    public double MinValid { get; }
    public double MaxValid { get; }

    public SensorProfile(string name, double nominal, double jitter, double minValid, double maxValid)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("Sensor name must not be empty.", nameof(name));
        }

        if (jitter < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(jitter), jitter, "Jitter must be non-negative.");
        }

        if (maxValid < minValid)
        {
            throw new ArgumentOutOfRangeException(nameof(maxValid), maxValid, "MaxValid must be >= MinValid.");
        }

        Name = name;
        Nominal = nominal;
        Jitter = jitter;
        MinValid = minValid;
        MaxValid = maxValid;
    }
}

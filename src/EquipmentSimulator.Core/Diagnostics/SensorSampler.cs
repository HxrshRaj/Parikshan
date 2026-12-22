using EquipmentSimulator.Core.Random;

namespace EquipmentSimulator.Core.Diagnostics;

/// <summary>
/// Produces live (simulated) sensor values for polling clients such as the
/// OPC UA and Modbus servers. It has its own random source so that polling a
/// tag never consumes draws from the robot's fault-injection stream, and it
/// never changes equipment state: it is a read-only "tag" view, unlike
/// <see cref="WaferHandlingRobot.RunDiagnostics"/>, which is a self-test.
/// </summary>
public sealed class SensorSampler
{
    private readonly object _sync = new();
    private readonly IReadOnlyList<SensorProfile> _profiles;
    private readonly IRandomSource _random;

    public SensorSampler(EquipmentOptions options, IRandomSource? random = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        _profiles = options.SensorProfiles;
        _random = random ?? new SystemRandomSource();
    }

    public IReadOnlyList<SensorProfile> Profiles => _profiles;

    /// <summary>Samples every configured sensor once.</summary>
    public IReadOnlyList<SensorReading> Sample()
    {
        lock (_sync)
        {
            return _profiles
                .Select(p => new SensorReading(p.Name, p.Nominal + ((_random.NextDouble() * 2.0) - 1.0) * p.Jitter, p.MinValid, p.MaxValid))
                .ToList();
        }
    }
}

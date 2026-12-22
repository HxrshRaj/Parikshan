using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EquipmentSimulator.Core;

namespace EquipmentSimulator.Qualification;

/// <summary>
/// SHA-256 over a canonical text form of <see cref="EquipmentOptions"/>, so IQ
/// can prove the configuration installed is the configuration that was
/// approved. Any change to a failure rate or sensor limit changes the checksum.
/// </summary>
public static class ConfigurationFingerprint
{
    public static string Canonical(EquipmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var sb = new StringBuilder();
        sb.Append("InitializationFailureRate=").Append(F(options.InitializationFailureRate)).Append('\n');
        foreach (var p in options.SensorProfiles.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            sb.Append("Sensor.").Append(p.Name)
              .Append(":nominal=").Append(F(p.Nominal))
              .Append(";jitter=").Append(F(p.Jitter))
              .Append(";min=").Append(F(p.MinValid))
              .Append(";max=").Append(F(p.MaxValid))
              .Append('\n');
        }

        return sb.ToString();
    }

    public static string Compute(EquipmentOptions options) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Canonical(options)))).ToLowerInvariant();

    private static string F(double value) => value.ToString("R", CultureInfo.InvariantCulture);
}

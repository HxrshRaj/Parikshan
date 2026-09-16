using EquipmentSimulator.Core;

namespace EquipmentSimulator.IntegrationTests.Support;

internal static class TestOptions
{
    /// <summary>
    /// Default sensor profiles retained, but self-test failure disabled, so
    /// Initialize() is deterministic for tests that aren't specifically
    /// exercising initialization fault injection.
    /// </summary>
    public static EquipmentOptions NeverFailInit() => new() { InitializationFailureRate = 0.0 };
}

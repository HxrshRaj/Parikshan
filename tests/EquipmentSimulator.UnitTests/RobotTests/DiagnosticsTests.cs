using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Random;
using EquipmentSimulator.UnitTests.Support;
using Xunit;

namespace EquipmentSimulator.UnitTests.RobotTests;

public class DiagnosticsTests
{
    // Jitter formula: value = nominal + (draw * 2 - 1) * jitter. A draw of 0.5 yields zero
    // jitter (dead center of the valid band), so it deterministically passes every sensor.
    private static readonly double[] CenteredDrawsForDefaultProfiles = { 0.5, 0.5, 0.5 };

    private static readonly EquipmentOptions SingleSensorOptions = new()
    {
        SensorProfiles = new[]
        {
            new SensorProfile("TestSensor", nominal: 50.0, jitter: 10.0, minValid: 45.0, maxValid: 55.0)
        }
    };

    [Fact]
    public void RunDiagnostics_FromIdle_AllReadingsCentered_PassesAndStaysIdle()
    {
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(CenteredDrawsForDefaultProfiles));

        var result = robot.RunDiagnostics();

        Assert.True(result.Passed);
        Assert.Equal(3, result.Readings.Count);
        Assert.All(result.Readings, r => Assert.True(r.IsWithinRange));
        Assert.Equal(EquipmentState.Idle, robot.State);
    }

    [Fact]
    public void RunDiagnostics_FromReady_AllReadingsCentered_PassesAndStaysReady()
    {
        // First draw satisfies Initialize()'s self-test (0.99 is well above the 0.02 failure rate);
        // the remaining three are the diagnostics sensor jitter draws.
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(0.99, 0.5, 0.5, 0.5));
        robot.Initialize();

        var result = robot.RunDiagnostics();

        Assert.True(result.Passed);
        Assert.Equal(EquipmentState.Ready, robot.State);
    }

    [Fact]
    public void RunDiagnostics_OneReadingOutOfRange_FailsAndTransitionsToError()
    {
        // draw = 0.999999 => value = 50 + (0.999999*2-1)*10 ~= 60, above maxValid (55) => out of range.
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(0.999999), SingleSensorOptions);

        var result = robot.RunDiagnostics();

        Assert.False(result.Passed);
        Assert.False(result.Readings.Single().IsWithinRange);
        Assert.Equal(EquipmentState.Error, robot.State);
    }

    [Theory]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Paused)]
    [InlineData(EquipmentState.Error)]
    [InlineData(EquipmentState.Maintenance)]
    [InlineData(EquipmentState.Initializing)]
    public void RunDiagnostics_WhenNotIdleOrReady_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        Assert.Throws<EquipmentPreconditionException>(robot.RunDiagnostics);
    }

    [Fact]
    public void RunDiagnostics_ReadingNamesMatchConfiguredSensorProfiles()
    {
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(CenteredDrawsForDefaultProfiles));

        var result = robot.RunDiagnostics();

        Assert.Equal(
            EquipmentOptions.Default.SensorProfiles.Select(p => p.Name),
            result.Readings.Select(r => r.Name));
    }

    [Fact]
    public void RunDiagnostics_WithNoConfiguredSensors_DoesNotSilentlyReportPass()
    {
        // A robot misconfigured with zero sensor profiles must fail fast rather than
        // let RunDiagnostics() vacuously report Passed=true (LINQ .All() on an empty
        // sequence is true), which would let an operator believe the equipment was
        // verified healthy when nothing was actually checked.
        var options = new EquipmentOptions { SensorProfiles = Array.Empty<SensorProfile>() };

        Assert.Throws<ArgumentException>(() => new WaferHandlingRobot(RobotTestHelpers.NeverFail(), options));
    }

    [Fact]
    public void RunDiagnostics_FailedRun_IsLoggedWithOutOfRangeDetail()
    {
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(0.999999), SingleSensorOptions);

        robot.RunDiagnostics();

        var log = robot.GetLog();
        var operationEntry = log[^2]; // last entry is the Error transition; second-to-last is the diagnostics operation
        Assert.False(operationEntry.Success);
        Assert.Contains("OUT-OF-RANGE", operationEntry.Description);
    }
}

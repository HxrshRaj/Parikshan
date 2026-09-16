using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Logging;
using EquipmentSimulator.Core.Random;
using EquipmentSimulator.UnitTests.Support;
using Xunit;

namespace EquipmentSimulator.UnitTests.RobotTests;

public class InitializeTests
{
    [Fact]
    public void Initialize_FromIdle_WhenSelfTestPasses_EndsInReady()
    {
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(0.99));

        robot.Initialize();

        Assert.Equal(EquipmentState.Ready, robot.State);
    }

    [Fact]
    public void Initialize_FromIdle_WhenSelfTestFails_EndsInError()
    {
        // Default InitializationFailureRate is 0.02; a draw of 0.0 is always below it.
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(0.0));

        robot.Initialize();

        Assert.Equal(EquipmentState.Error, robot.State);
    }

    [Fact]
    public void Initialize_LogsBothTransitions_InOrder_WithMonotonicTimestamps()
    {
        var robot = new WaferHandlingRobot(new ScriptedRandomSource(0.99));

        robot.Initialize();

        var log = robot.GetLog();
        Assert.Equal(2, log.Count);

        Assert.Equal(EquipmentLogEventType.Transition, log[0].EventType);
        Assert.Equal(EquipmentState.Idle, log[0].FromState);
        Assert.Equal(EquipmentState.Initializing, log[0].ToState);

        Assert.Equal(EquipmentLogEventType.Transition, log[1].EventType);
        Assert.Equal(EquipmentState.Initializing, log[1].FromState);
        Assert.Equal(EquipmentState.Ready, log[1].ToState);

        Assert.True(log[1].TimestampUtc >= log[0].TimestampUtc);
    }

    [Theory]
    [InlineData(EquipmentState.Ready)]
    [InlineData(EquipmentState.Running)]
    [InlineData(EquipmentState.Paused)]
    [InlineData(EquipmentState.Error)]
    [InlineData(EquipmentState.Maintenance)]
    public void Initialize_FromNonIdleState_ThrowsPreconditionException(EquipmentState startingState)
    {
        var robot = RobotStateBuilder.Build(startingState);

        var ex = Assert.Throws<EquipmentPreconditionException>(robot.Initialize);
        Assert.Contains("Initialize", ex.Message);
        Assert.Equal(startingState, robot.State);
    }

    [Fact]
    public void BeginInitialize_ThenEmergencyStop_ReachesErrorWithoutRunningSelfTest()
    {
        // Regression test for the dead-Initializing-state bug: a synchronous
        // Initialize() could never be interrupted because no other operation
        // could observe the Initializing state while it held the lock.
        var robot = new WaferHandlingRobot(RobotTestHelpers.NeverFail());

        robot.BeginInitialize();
        Assert.Equal(EquipmentState.Initializing, robot.State);

        robot.EmergencyStop();

        Assert.Equal(EquipmentState.Error, robot.State);
    }

    [Fact]
    public void CompleteInitialize_WhenNotInitializing_ThrowsPreconditionException()
    {
        var robot = new WaferHandlingRobot();

        Assert.Throws<EquipmentPreconditionException>(robot.CompleteInitialize);
    }

    [Fact]
    public void RejectedInitialize_IsLoggedAsFailedOperation_NotSilently()
    {
        var robot = RobotStateBuilder.Build(EquipmentState.Error);

        Assert.ThrowsAny<Exception>(robot.Initialize);

        var lastEntry = robot.GetLog()[^1];
        Assert.False(lastEntry.Success);
        Assert.Equal(EquipmentLogEventType.Operation, lastEntry.EventType);
    }
}

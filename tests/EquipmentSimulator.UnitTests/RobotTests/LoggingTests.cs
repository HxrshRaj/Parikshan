using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Logging;
using EquipmentSimulator.UnitTests.Support;
using Xunit;

namespace EquipmentSimulator.UnitTests.RobotTests;

public class LoggingTests
{
    [Fact]
    public void GetLog_ReturnsSnapshot_NotLiveView()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        var firstSnapshot = robot.GetLog();
        robot.LoadWafer("W1");
        var secondSnapshot = robot.GetLog();

        Assert.True(firstSnapshot.Count < secondSnapshot.Count);
    }

    [Fact]
    public void EveryRejectedOperation_ProducesAFailedLogEntry_NeverSilent()
    {
        var robot = new WaferHandlingRobot(RobotTestHelpers.NeverFail());

        Assert.ThrowsAny<Exception>(() => robot.LoadWafer("W1")); // Idle, not Ready

        var entry = Assert.Single(robot.GetLog());
        Assert.False(entry.Success);
        Assert.Equal(EquipmentLogEventType.Operation, entry.EventType);
    }

    [Fact]
    public void LogEntries_AreOrderedByOccurrence_TimestampsNeverDecrease()
    {
        var robot = RobotTestHelpers.CreateReadyRobotWithWafer();
        robot.StartProcess(new EquipmentSimulator.Core.Process.ProcessRecipe("R", 3));
        robot.ExecuteNextStep();
        robot.ExecuteNextStep();
        robot.ExecuteNextStep();

        var log = robot.GetLog();

        for (var i = 1; i < log.Count; i++)
        {
            Assert.True(log[i].TimestampUtc >= log[i - 1].TimestampUtc);
        }
    }

    [Fact]
    public void SuccessfulOperation_ThatDoesNotTransitionState_LogsFromAndToAsSameState()
    {
        var robot = RobotTestHelpers.CreateReadyRobot();

        robot.LoadWafer("W1");

        var entry = robot.GetLog()[^1];
        Assert.Equal(EquipmentState.Ready, entry.FromState);
        Assert.Equal(EquipmentState.Ready, entry.ToState);
    }
}

using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Process;

namespace EquipmentSimulator.UnitTests.Support;

/// <summary>
/// Drives a fresh <see cref="WaferHandlingRobot"/> into an arbitrary target
/// state via legitimate public operations only (never reflection), so
/// precondition tests can be written as a single data-driven Theory over
/// "every state the operation under test should reject".
/// </summary>
internal static class RobotStateBuilder
{
    public static WaferHandlingRobot Build(EquipmentState targetState)
    {
        var robot = new WaferHandlingRobot(RobotTestHelpers.NeverFail());

        switch (targetState)
        {
            case EquipmentState.Idle:
                break;
            case EquipmentState.Initializing:
                robot.BeginInitialize();
                break;
            case EquipmentState.Ready:
                robot.Initialize();
                break;
            case EquipmentState.Running:
                robot.Initialize();
                robot.LoadWafer("W-STATE-BUILDER");
                robot.StartProcess(new ProcessRecipe("SETUP-RECIPE", stepCount: 5));
                break;
            case EquipmentState.Paused:
                robot.Initialize();
                robot.LoadWafer("W-STATE-BUILDER");
                robot.StartProcess(new ProcessRecipe("SETUP-RECIPE", stepCount: 5));
                robot.Pause();
                break;
            case EquipmentState.Error:
                robot.Initialize();
                robot.EmergencyStop();
                break;
            case EquipmentState.Maintenance:
                robot.BeginMaintenance();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(targetState), targetState, "No recipe to reach this state.");
        }

        if (robot.State != targetState)
        {
            throw new InvalidOperationException($"RobotStateBuilder failed to reach {targetState}; robot is in {robot.State}.");
        }

        return robot;
    }
}

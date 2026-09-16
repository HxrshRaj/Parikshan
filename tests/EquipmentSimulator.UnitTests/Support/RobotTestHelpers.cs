using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Process;
using EquipmentSimulator.Core.Random;

namespace EquipmentSimulator.UnitTests.Support;

/// <summary>
/// Shared helpers for driving a <see cref="WaferHandlingRobot"/> into a
/// specific state before exercising the operation under test, using a
/// never-fail scripted random source so setup steps don't accidentally
/// trigger the very fault-injection behavior being isolated elsewhere.
/// </summary>
internal static class RobotTestHelpers
{
    /// <summary>An IRandomSource that always reports "no failure" (draws close to 1.0).</summary>
    public static IRandomSource NeverFail() => new ScriptedRandomSource(RepeatedValue(0.999999, 256));

    /// <summary>An IRandomSource that always reports "failure" (draws 0.0, below any positive failure rate).</summary>
    public static IRandomSource AlwaysFail() => new ScriptedRandomSource(RepeatedValue(0.0, 256));

    private static double[] RepeatedValue(double value, int count)
    {
        var array = new double[count];
        Array.Fill(array, value);
        return array;
    }

    public static WaferHandlingRobot CreateReadyRobot(IRandomSource? randomSource = null, EquipmentOptions? options = null)
    {
        var robot = new WaferHandlingRobot(randomSource ?? NeverFail(), options);
        robot.Initialize();
        return robot;
    }

    public static WaferHandlingRobot CreateReadyRobotWithWafer(string waferId = "W-0001", IRandomSource? randomSource = null, EquipmentOptions? options = null)
    {
        var robot = CreateReadyRobot(randomSource, options);
        robot.LoadWafer(waferId);
        return robot;
    }

    public static WaferHandlingRobot CreateRunningRobot(ProcessRecipe recipe, IRandomSource? randomSource = null, string waferId = "W-0001")
    {
        var robot = CreateReadyRobotWithWafer(waferId, randomSource ?? NeverFail());
        robot.StartProcess(recipe);
        return robot;
    }

    public static WaferHandlingRobot CreateErrorRobot()
    {
        var robot = CreateReadyRobot();
        robot.EmergencyStop();
        return robot;
    }

    public static WaferHandlingRobot CreateMaintenanceRobot()
    {
        var robot = new WaferHandlingRobot(NeverFail());
        robot.BeginMaintenance();
        return robot;
    }
}

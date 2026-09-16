namespace EquipmentSimulator.Core.Exceptions;

/// <summary>
/// Thrown when an operation is requested but the equipment's current state or
/// internal condition (e.g. no wafer loaded) does not satisfy that
/// operation's preconditions. This is the expected, everyday rejection path
/// (operator tried to start a process with no wafer loaded, tried to load a
/// second wafer, etc.) as opposed to <see cref="InvalidStateTransitionException"/>,
/// which indicates a defect in the robot's internal transition logic.
/// </summary>
public sealed class EquipmentPreconditionException : Exception
{
    public EquipmentPreconditionException(string message) : base(message)
    {
    }
}

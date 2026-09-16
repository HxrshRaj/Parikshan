namespace EquipmentSimulator.Core.Logging;

/// <summary>Category of an equipment log entry.</summary>
public enum EquipmentLogEventType
{
    /// <summary>A state machine transition (or a rejected attempt at one).</summary>
    Transition,

    /// <summary>A non-transitioning operation, e.g. LoadWafer while state stays Ready.</summary>
    Operation
}

/// <summary>
/// A single structured record of equipment activity: a state transition or an
/// operation, with an explicit UTC timestamp. This is the durable audit trail
/// a real equipment controller would emit for traceability and, in this
/// project, is what integration tests assert against to prove behavior
/// actually happened rather than just trusting a return value.
/// </summary>
public sealed record EquipmentLogEntry(
    DateTimeOffset TimestampUtc,
    EquipmentLogEventType EventType,
    EquipmentState FromState,
    EquipmentState ToState,
    string Description,
    bool Success);

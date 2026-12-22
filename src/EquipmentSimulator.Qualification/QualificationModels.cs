namespace EquipmentSimulator.Qualification;

/// <summary>The three qualification phases, in the order they must be executed.</summary>
public enum QualificationPhase
{
    /// <summary>Installation Qualification: is the right thing installed and configured?</summary>
    IQ,

    /// <summary>Operational Qualification: does every operating mode and limit behave as specified?</summary>
    OQ,

    /// <summary>Performance Qualification: does it hold spec over many production-like cycles?</summary>
    PQ
}

/// <summary>One executed test step with its acceptance criterion and the observed result.</summary>
public sealed record QualificationTestResult(
    string TestId,
    QualificationPhase Phase,
    string Title,
    string AcceptanceCriterion,
    string Expected,
    string Actual,
    bool Passed);

/// <summary>Production-like run statistics measured during PQ. Times come from the simulated cycle-time model, not a wall clock.</summary>
public sealed record PqMetrics(
    int CyclesAttempted,
    int WafersCompleted,
    int ProcessFaults,
    int InitializationFaults,
    int Recoveries,
    double SimulatedHours,
    double ThroughputWafersPerHour,
    double YieldPercent,
    double FaultRatePercent,
    int UnexpectedExceptions,
    double WallClockMilliseconds);

/// <summary>Everything a report needs: header metadata, the results, and the overall verdict.</summary>
public sealed record QualificationRun(
    string ReportNumber,
    int Revision,
    string EquipmentId,
    string SoftwareVersion,
    string? SourceRevision,
    DateTimeOffset ExecutedUtc,
    string ExecutedBy,
    IReadOnlyList<QualificationTestResult> Results,
    PqMetrics? PqMetrics)
{
    public bool PhasePassed(QualificationPhase phase) =>
        Results.Where(r => r.Phase == phase).All(r => r.Passed) && Results.Any(r => r.Phase == phase);

    public bool OverallPassed => Enum.GetValues<QualificationPhase>().All(PhasePassed);

    public int PassedCount => Results.Count(r => r.Passed);

    public int FailedCount => Results.Count(r => !r.Passed);
}

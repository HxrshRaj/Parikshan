using System.Diagnostics;
using System.Globalization;
using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Process;
using EquipmentSimulator.Core.Random;

namespace EquipmentSimulator.Qualification;

/// <summary>
/// Simulated time each operation takes. The simulator has no real motion, so
/// throughput is computed from this model, not from a wall clock; the report
/// prints the model so a reader can see exactly where the number comes from.
/// </summary>
public sealed record CycleTimeModel(
    double LoadSeconds = 12,
    double UnloadSeconds = 12,
    double StepSeconds = 45,
    double InitializeSeconds = 30,
    double RecoverySeconds = 900,
    double DiagnosticsSeconds = 20);

/// <summary>PQ acceptance criteria and run parameters, fixed before the run.</summary>
public sealed record PqSpecification
{
    public int Cycles { get; init; } = 1000;

    public int Seed { get; init; } = 20261222;

    public int DiagnosticsEveryNCycles { get; init; } = 25;

    public string RecipeId { get; init; } = "PQ-ETCH";

    public int StepCount { get; init; } = 5;

    public double StepFailureRate { get; init; } = 0.002;

    public double MinYieldPercent { get; init; } = 97.0;

    public double MinThroughputWafersPerHour { get; init; } = 10.0;

    public double MaxFaultRatePercent { get; init; } = 3.0;

    public CycleTimeModel TimeModel { get; init; } = new();
}

/// <summary>
/// Performance Qualification: N back-to-back simulated production cycles
/// (load, run recipe, unload) with a seeded random source, periodic
/// diagnostics and fault recovery through maintenance, then checks
/// throughput, yield and fault rate against the specification.
/// </summary>
public static class PerformanceQualification
{
    public static (IReadOnlyList<QualificationTestResult> Results, PqMetrics Metrics) Run(EquipmentOptions options, PqSpecification spec)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(spec);
        if (spec.Cycles <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(spec), spec.Cycles, "PQ needs at least one cycle.");
        }

        var wall = Stopwatch.StartNew();
        var robot = new WaferHandlingRobot(new SystemRandomSource(spec.Seed), options);
        var recipe = new ProcessRecipe(spec.RecipeId, spec.StepCount, spec.StepFailureRate);
        var t = spec.TimeModel;
        double seconds = 0;
        int completed = 0, processFaults = 0, initFaults = 0, recoveries = 0, unexpected = 0;

        void Recover()
        {
            robot.BeginMaintenance();
            robot.CompleteMaintenance();
            recoveries++;
            seconds += t.RecoverySeconds;
        }

        void EnsureReady()
        {
            // Bounded so a tool that never passes self-test cannot loop forever.
            for (var attempt = 0; attempt < 10 && robot.State != EquipmentState.Ready; attempt++)
            {
                if (robot.State == EquipmentState.Error)
                {
                    Recover();
                }

                robot.Initialize();
                seconds += t.InitializeSeconds;
                if (robot.State == EquipmentState.Error)
                {
                    initFaults++;
                }
            }
        }

        for (var cycle = 1; cycle <= spec.Cycles; cycle++)
        {
            try
            {
                EnsureReady();
                if (spec.DiagnosticsEveryNCycles > 0 && cycle % spec.DiagnosticsEveryNCycles == 0)
                {
                    robot.RunDiagnostics();
                    seconds += t.DiagnosticsSeconds;
                    EnsureReady();
                }

                robot.LoadWafer($"PQ-W{cycle:D5}");
                seconds += t.LoadSeconds;
                var outcome = robot.RunProcessToCompletion(recipe);
                seconds += outcome.Completed ? spec.StepCount * t.StepSeconds : (outcome.StepsCompleted + 1) * t.StepSeconds;

                if (outcome.Completed)
                {
                    robot.UnloadWafer();
                    seconds += t.UnloadSeconds;
                    completed++;
                }
                else
                {
                    processFaults++;
                    Recover(); // maintenance close-out removes the wafer (counted as scrap)
                }
            }
            catch (Exception ex) when (ex is EquipmentPreconditionException or InvalidStateTransitionException)
            {
                unexpected++;
                if (robot.State == EquipmentState.Error)
                {
                    Recover();
                }
            }
        }

        wall.Stop();
        var hours = seconds / 3600.0;
        var metrics = new PqMetrics(
            spec.Cycles,
            completed,
            processFaults,
            initFaults,
            recoveries,
            Math.Round(hours, 3),
            Math.Round(completed / hours, 2),
            Math.Round(100.0 * completed / spec.Cycles, 2),
            Math.Round(100.0 * (processFaults + initFaults) / spec.Cycles, 2),
            unexpected,
            Math.Round(wall.Elapsed.TotalMilliseconds, 1));

        var results = new List<QualificationTestResult>
        {
            Result("PQ-001", "Yield", $"Yield >= {F(spec.MinYieldPercent)}% over {spec.Cycles} cycles",
                $">= {F(spec.MinYieldPercent)}%", $"{F(metrics.YieldPercent)}%", metrics.YieldPercent >= spec.MinYieldPercent),
            Result("PQ-002", "Throughput (simulated time model)", $"Throughput >= {F(spec.MinThroughputWafersPerHour)} wafers/hour",
                $">= {F(spec.MinThroughputWafersPerHour)} wph", $"{F(metrics.ThroughputWafersPerHour)} wph", metrics.ThroughputWafersPerHour >= spec.MinThroughputWafersPerHour),
            Result("PQ-003", "Fault rate", $"(process + self-test faults) / cycles <= {F(spec.MaxFaultRatePercent)}%",
                $"<= {F(spec.MaxFaultRatePercent)}%", $"{F(metrics.FaultRatePercent)}%", metrics.FaultRatePercent <= spec.MaxFaultRatePercent),
            Result("PQ-004", "No unexpected controller rejections", "Zero commands refused during the production sequence",
                "0", unexpected.ToString(CultureInfo.InvariantCulture), unexpected == 0),
            Result("PQ-005", "Wafer accounting", "Completed + scrapped wafers equals cycles attempted",
                spec.Cycles.ToString(CultureInfo.InvariantCulture),
                (completed + processFaults + unexpected).ToString(CultureInfo.InvariantCulture),
                completed + processFaults + unexpected == spec.Cycles && unexpected == 0)
        };

        return (results, metrics);
    }

    private static QualificationTestResult Result(string id, string title, string criterion, string expected, string actual, bool passed) =>
        new(id, QualificationPhase.PQ, title, criterion, expected, actual, passed);

    private static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
}

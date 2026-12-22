using System.Globalization;
using System.Text.Json;
using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Recipes;

namespace EquipmentSimulator.Qualification;

/// <summary>Entry in the qualification register: one line per issued report.</summary>
public sealed record RegisterEntry(string ReportNumber, int Revision, DateTimeOffset ExecutedUtc, bool Passed, int PassedCount, int FailedCount, string RecordHash, string? SourceRevision);

/// <summary>
/// Runs IQ, then OQ, then PQ, and writes the numbered report files plus an
/// append-only register (<c>register.json</c>) to an output folder, so every
/// issued report keeps its number and is never overwritten. Per normal
/// qualification practice, a failed phase stops later phases: OQ is not run
/// on a failed installation and PQ is not run on a failed OQ.
/// </summary>
public static class QualificationCommand
{
    public static QualificationRun Execute(
        InstallationManifest manifest,
        EquipmentOptions options,
        RecipeStore recipes,
        PqSpecification pqSpec,
        string reportNumber,
        int revision,
        string executedBy,
        string? sourceRevision,
        DateTimeOffset now)
    {
        var results = new List<QualificationTestResult>();
        PqMetrics? metrics = null;

        var iq = InstallationQualification.Run(manifest, InstallationSnapshot.Capture(options, recipes));
        results.AddRange(iq);
        if (iq.All(r => r.Passed))
        {
            var oq = OperationalQualification.Run(options);
            results.AddRange(oq);
            if (oq.All(r => r.Passed))
            {
                var (pq, m) = PerformanceQualification.Run(options, pqSpec);
                results.AddRange(pq);
                metrics = m;
            }
        }

        var version = typeof(WaferHandlingRobot).Assembly.GetName().Version?.ToString() ?? "unknown";
        return new QualificationRun(reportNumber, revision, manifest.EquipmentId, version, sourceRevision, now, executedBy, results, metrics);
    }

    /// <summary>Seeds the recipe store with the approved production recipe the manifest expects.</summary>
    public static RecipeStore DefaultRecipes(Func<DateTimeOffset>? clock = null) => RecipeSeed.CreateDefault(clock);

    /// <summary>
    /// CLI: <c>--manifest path --out dir [--cycles N] [--seed N] [--executed-by name] [--source-revision sha]</c>.
    /// Returns 0 when every phase passed, 1 when any test failed, 2 on bad arguments.
    /// </summary>
    public static int Run(string[] args, TextWriter output, Func<DateTimeOffset>? clock = null)
    {
        var opts = ParseArgs(args);
        if (opts is null || !opts.TryGetValue("manifest", out var manifestPath) || !opts.TryGetValue("out", out var outDir))
        {
            output.WriteLine("usage: qualify --manifest <iq-manifest.json> --out <dir> [--cycles N] [--seed N] [--executed-by NAME] [--source-revision SHA]");
            return 2;
        }

        var manifest = InstallationManifest.Parse(File.ReadAllText(manifestPath));
        var spec = new PqSpecification
        {
            Cycles = opts.TryGetValue("cycles", out var c) ? int.Parse(c, CultureInfo.InvariantCulture) : 1000,
            Seed = opts.TryGetValue("seed", out var s) ? int.Parse(s, CultureInfo.InvariantCulture) : 20261222
        };
        var now = (clock ?? (() => DateTimeOffset.UtcNow))();

        Directory.CreateDirectory(outDir);
        var registerPath = Path.Combine(outDir, "register.json");
        var register = File.Exists(registerPath)
            ? JsonSerializer.Deserialize<List<RegisterEntry>>(File.ReadAllText(registerPath)) ?? new List<RegisterEntry>()
            : new List<RegisterEntry>();
        var reportNumber = $"QR-{register.Count + 1:D4}";

        var run = Execute(
            manifest, EquipmentOptions.Default, DefaultRecipes(() => now), spec, reportNumber, 1,
            opts.GetValueOrDefault("executed-by", "automated-protocol"), opts.GetValueOrDefault("source-revision"), now);

        var json = QualificationReportWriter.ToJson(run);
        var hash = QualificationReportWriter.RecordHash(json);
        File.WriteAllText(Path.Combine(outDir, $"{reportNumber}.json"), json);
        File.WriteAllText(Path.Combine(outDir, $"{reportNumber}.html"), QualificationReportWriter.ToHtml(run, hash));
        register.Add(new RegisterEntry(reportNumber, run.Revision, now, run.OverallPassed, run.PassedCount, run.FailedCount, hash, run.SourceRevision));
        File.WriteAllText(registerPath, JsonSerializer.Serialize(register, new JsonSerializerOptions { WriteIndented = true }));

        output.WriteLine($"{reportNumber}: {(run.OverallPassed ? "PASS" : "FAIL")} ({run.PassedCount} passed, {run.FailedCount} failed)");
        foreach (var phase in Enum.GetValues<QualificationPhase>())
        {
            output.WriteLine($"  {phase}: {(run.PhasePassed(phase) ? "PASS" : "FAIL")}");
        }

        if (run.PqMetrics is { } m)
        {
            output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"  PQ: {m.CyclesAttempted} cycles, yield {m.YieldPercent}%, throughput {m.ThroughputWafersPerHour} wph (simulated time), fault rate {m.FaultRatePercent}%"));
        }

        output.WriteLine($"  record sha256 {hash}");
        return run.OverallPassed ? 0 : 1;
    }

    private static Dictionary<string, string>? ParseArgs(string[] args)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var i = 0; i < args.Length; i += 2)
        {
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length)
            {
                return null;
            }

            result[args[i][2..]] = args[i + 1];
        }

        return result;
    }
}

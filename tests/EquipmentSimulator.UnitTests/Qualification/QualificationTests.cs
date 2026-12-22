using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Recipes;
using EquipmentSimulator.Qualification;

namespace EquipmentSimulator.UnitTests.Qualification;

public class QualificationTests
{
    private static InstallationManifest Manifest(EquipmentOptions? options = null) => new()
    {
        EquipmentId = "TEST-01",
        RequiredRuntimeMajorVersion = Environment.Version.Major,
        CoreAssemblyVersion = typeof(WaferHandlingRobot).Assembly.GetName().Version!.ToString(),
        ConfigurationChecksum = ConfigurationFingerprint.Compute(options ?? EquipmentOptions.Default),
        RequiredSensors = new[] { "ChamberTemperatureC", "ChamberPressureTorr", "ArmVibrationMm" },
        RequiredRecipes = new[] { RecipeSeed.PlasmaEtch }
    };

    private static InstallationSnapshot Snapshot(EquipmentOptions? options = null, RecipeStore? recipes = null) =>
        InstallationSnapshot.Capture(options ?? EquipmentOptions.Default, recipes ?? RecipeSeed.CreateDefault());

    [Fact]
    public void IQ_passes_on_matching_installation()
    {
        var results = InstallationQualification.Run(Manifest(), Snapshot());
        Assert.All(results, r => Assert.True(r.Passed, $"{r.TestId} {r.Title}: {r.Actual}"));
        Assert.All(results, r => Assert.Equal(QualificationPhase.IQ, r.Phase));
        Assert.Equal(results.Count, results.Select(r => r.TestId).Distinct().Count());
    }

    [Fact]
    public void IQ_fails_when_configuration_changed()
    {
        var changed = new EquipmentOptions { InitializationFailureRate = 0.03 };
        var results = InstallationQualification.Run(Manifest(), Snapshot(changed));
        var checksum = Assert.Single(results, r => r.Title == "Configuration checksum");
        Assert.False(checksum.Passed);
    }

    [Fact]
    public void IQ_fails_on_wrong_runtime_core_version_and_failure_rate()
    {
        var manifest = Manifest() with { RequiredRuntimeMajorVersion = 99, CoreAssemblyVersion = "0.0.0.1", MaxInitializationFailureRate = 0.001 };
        var results = InstallationQualification.Run(manifest, Snapshot());
        Assert.False(results.Single(r => r.Title == ".NET runtime version").Passed);
        Assert.False(results.Single(r => r.Title == "Simulator core assembly version").Passed);
        Assert.False(results.Single(r => r.Title == "Self-test failure rate within limit").Passed);
    }

    [Fact]
    public void IQ_fails_on_missing_sensor_and_insane_range()
    {
        var options = new EquipmentOptions
        {
            SensorProfiles = new[] { new SensorProfile("ChamberTemperatureC", nominal: 90, jitter: 1, minValid: 55, maxValid: 75) }
        };
        var results = InstallationQualification.Run(Manifest(options), Snapshot(options));
        Assert.False(results.Single(r => r.Title == "Required sensor present: ArmVibrationMm").Passed);
        Assert.False(results.Single(r => r.Title == "Sensor range sane: ChamberTemperatureC").Passed);
    }

    [Fact]
    public void IQ_fails_when_required_recipe_missing_or_unapproved()
    {
        Assert.False(InstallationQualification.Run(Manifest(), InstallationSnapshot.Capture(EquipmentOptions.Default, null)).Last().Passed);
        var store = new RecipeStore();
        store.Submit(RecipeSeed.PlasmaEtch, new RecipeContent(5, 0), "a", "x");
        Assert.False(InstallationQualification.Run(Manifest(), Snapshot(recipes: store)).Last().Passed);
        Assert.False(InstallationQualification.Run(Manifest(), Snapshot(recipes: new RecipeStore())).Last().Passed);
    }

    [Fact]
    public void IQ_guards_nulls()
    {
        Assert.Throws<ArgumentNullException>(() => InstallationQualification.Run(null!, Snapshot()));
        Assert.Throws<ArgumentNullException>(() => InstallationQualification.Run(Manifest(), null!));
    }

    [Fact]
    public void Fingerprint_is_stable_and_sensitive()
    {
        Assert.Equal(ConfigurationFingerprint.Compute(EquipmentOptions.Default), ConfigurationFingerprint.Compute(new EquipmentOptions()));
        Assert.NotEqual(ConfigurationFingerprint.Compute(EquipmentOptions.Default), ConfigurationFingerprint.Compute(new EquipmentOptions { InitializationFailureRate = 0.021 }));
        Assert.Contains("Sensor.ArmVibrationMm", ConfigurationFingerprint.Canonical(EquipmentOptions.Default));
        Assert.Throws<ArgumentNullException>(() => ConfigurationFingerprint.Canonical(null!));
    }

    [Fact]
    public void Manifest_round_trips_through_json()
    {
        var m = Manifest();
        var back = InstallationManifest.Parse(m.ToJson());
        Assert.Equal(m.ConfigurationChecksum, back.ConfigurationChecksum);
        Assert.Equal(m.RequiredSensors, back.RequiredSensors);
        Assert.Throws<InvalidDataException>(() => InstallationManifest.Parse("null"));
    }

    [Fact]
    public void Committed_manifest_matches_the_shipped_default_configuration()
    {
        // Guards the repo itself: if someone edits EquipmentOptions.Default without
        // re-baselining qualification/iq-manifest.json, this fails in CI.
        var path = Path.Combine(RepoRoot(), "qualification", "iq-manifest.json");
        var manifest = InstallationManifest.Parse(File.ReadAllText(path));
        Assert.Equal(ConfigurationFingerprint.Compute(EquipmentOptions.Default), manifest.ConfigurationChecksum);
    }

    [Fact]
    public void OQ_passes_on_default_configuration_and_covers_all_modes()
    {
        var results = OperationalQualification.Run(EquipmentOptions.Default);
        Assert.All(results, r => Assert.True(r.Passed, $"{r.TestId} {r.Title}: expected {r.Expected}, got {r.Actual}"));
        Assert.True(results.Count >= 30);
        Assert.Contains(results, r => r.Title == "Emergency stop from Paused");
        Assert.Contains(results, r => r.Title == "Every state reachable" && r.Actual == "7/7");
        Assert.Throws<ArgumentNullException>(() => OperationalQualification.Run(null!));
    }

    [Fact]
    public void OQ_records_a_failed_check_instead_of_aborting()
    {
        // Nominal outside its own band: the "Diagnostics in spec" test must record the
        // observed failure as a failed test rather than abort the protocol.
        var bad = new EquipmentOptions { SensorProfiles = new[] { new SensorProfile("ChamberTemperatureC", 90, 0, 55, 75) } };
        var results = OperationalQualification.Run(bad);
        var inSpec = results.Single(r => r.Title == "Diagnostics in spec");
        Assert.False(inSpec.Passed);
        Assert.Equal("failed:Error", inSpec.Actual);
    }

    [Fact]
    public void PQ_meets_spec_with_seeded_run_and_is_reproducible()
    {
        var spec = new PqSpecification { Cycles = 300 };
        var (results, metrics) = PerformanceQualification.Run(EquipmentOptions.Default, spec);
        var (_, again) = PerformanceQualification.Run(EquipmentOptions.Default, spec);

        Assert.All(results, r => Assert.True(r.Passed, $"{r.TestId}: {r.Actual}"));
        Assert.Equal(300, metrics.CyclesAttempted);
        Assert.Equal(metrics.WafersCompleted, again.WafersCompleted);
        Assert.Equal(metrics.ThroughputWafersPerHour, again.ThroughputWafersPerHour);
        Assert.Equal(300, metrics.WafersCompleted + metrics.ProcessFaults);
    }

    [Fact]
    public void PQ_fails_spec_when_tool_is_unreliable()
    {
        var spec = new PqSpecification { Cycles = 200, StepFailureRate = 0.05 };
        var (results, metrics) = PerformanceQualification.Run(EquipmentOptions.Default, spec);
        Assert.False(results.Single(r => r.TestId == "PQ-001").Passed);
        Assert.False(results.Single(r => r.TestId == "PQ-003").Passed);
        Assert.True(metrics.ProcessFaults > 0);
        Assert.True(metrics.Recoveries >= metrics.ProcessFaults);
    }

    [Fact]
    public void PQ_counts_controller_rejections_when_tool_never_initializes()
    {
        var neverInit = new EquipmentOptions { InitializationFailureRate = 1.0 };
        var (results, metrics) = PerformanceQualification.Run(neverInit, new PqSpecification { Cycles = 3, DiagnosticsEveryNCycles = 0 });
        Assert.Equal(3, metrics.UnexpectedExceptions);
        Assert.Equal(0, metrics.WafersCompleted);
        Assert.False(results.Single(r => r.TestId == "PQ-004").Passed);
        Assert.False(results.Single(r => r.TestId == "PQ-005").Passed);
    }

    [Fact]
    public void PQ_validates_arguments()
    {
        Assert.Throws<ArgumentNullException>(() => PerformanceQualification.Run(null!, new PqSpecification()));
        Assert.Throws<ArgumentNullException>(() => PerformanceQualification.Run(EquipmentOptions.Default, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => PerformanceQualification.Run(EquipmentOptions.Default, new PqSpecification { Cycles = 0 }));
    }

    [Fact]
    public void Execute_stops_after_failed_IQ()
    {
        var manifest = Manifest() with { ConfigurationChecksum = "deadbeef" };
        var run = QualificationCommand.Execute(manifest, EquipmentOptions.Default, RecipeSeed.CreateDefault(), new PqSpecification { Cycles = 10 }, "QR-T", 1, "tester", null, DateTimeOffset.UnixEpoch);
        Assert.False(run.PhasePassed(QualificationPhase.IQ));
        Assert.DoesNotContain(run.Results, r => r.Phase != QualificationPhase.IQ);
        Assert.False(run.PhasePassed(QualificationPhase.OQ)); // not executed counts as not passed
        Assert.Null(run.PqMetrics);
        Assert.False(run.OverallPassed);
    }

    [Fact]
    public void Execute_stops_after_failed_OQ()
    {
        // IQ passes (checksum matches, no sensor requirements) but the sensor sits outside
        // its own band, so OQ's in-spec diagnostics test fails and PQ must not run.
        var outOfBand = new EquipmentOptions { SensorProfiles = new[] { new SensorProfile("ChamberTemperatureC", 80, 0, 55, 75) } };
        var m2 = Manifest(outOfBand) with { RequiredSensors = Array.Empty<string>() };
        var run = QualificationCommand.Execute(m2, outOfBand, RecipeSeed.CreateDefault(), new PqSpecification { Cycles = 10 }, "QR-T", 1, "tester", "abc", DateTimeOffset.UnixEpoch);
        Assert.True(run.PhasePassed(QualificationPhase.IQ));
        Assert.False(run.PhasePassed(QualificationPhase.OQ));
        Assert.DoesNotContain(run.Results, r => r.Phase == QualificationPhase.PQ);
    }

    [Fact]
    public void Report_json_round_trips_and_html_has_every_test_and_signoff()
    {
        var run = QualificationCommand.Execute(Manifest(), EquipmentOptions.Default, RecipeSeed.CreateDefault(), new PqSpecification { Cycles = 50 }, "QR-0042", 2, "ci <bot>", "abc123", new DateTimeOffset(2026, 12, 22, 9, 0, 0, TimeSpan.Zero));
        var json = QualificationReportWriter.ToJson(run);
        var back = QualificationReportWriter.FromJson(json);
        Assert.Equal(run.Results.Count, back.Results.Count);
        Assert.Equal(run.PqMetrics, back.PqMetrics);

        var hash = QualificationReportWriter.RecordHash(json);
        var html = QualificationReportWriter.ToHtml(run, hash);
        Assert.Contains("QR-0042", html);
        Assert.Contains("SIMULATED EQUIPMENT", html);
        Assert.Contains(hash, html);
        Assert.Contains("Approved by (Quality)", html);
        Assert.Contains("ci &lt;bot&gt;", html); // encoded
        Assert.All(run.Results, r => Assert.Contains(r.TestId, html));
        Assert.Throws<InvalidDataException>(() => QualificationReportWriter.FromJson("null"));
        Assert.Throws<ArgumentNullException>(() => QualificationReportWriter.ToHtml(null!, hash));
    }

    [Fact]
    public void Html_marks_unexecuted_phase_and_failures()
    {
        var run = new QualificationRun("QR-1", 1, "E", "1.0", null, DateTimeOffset.UnixEpoch, "x",
            new[] { new QualificationTestResult("IQ-001", QualificationPhase.IQ, "t", "c", "a", "b", false) }, null);
        var html = QualificationReportWriter.ToHtml(run, "h");
        Assert.Contains("Not executed.", html);
        Assert.Contains("class=\"fail\">FAIL", html);
        Assert.Contains("not recorded", html);
        Assert.Equal(0, run.PassedCount);
        Assert.Equal(1, run.FailedCount);
    }

    [Fact]
    public void Cli_writes_numbered_reports_and_register_and_never_overwrites()
    {
        var dir = Path.Combine(Path.GetTempPath(), "parikshan-qr-" + Guid.NewGuid().ToString("N"));
        var manifestPath = Path.Combine(dir, "m.json");
        Directory.CreateDirectory(dir);
        File.WriteAllText(manifestPath, Manifest().ToJson());
        try
        {
            var outDir = Path.Combine(dir, "out");
            var sw = new StringWriter();
            var args = new[] { "--manifest", manifestPath, "--out", outDir, "--cycles", "40", "--seed", "7", "--executed-by", "tester", "--source-revision", "abc" };
            Assert.Equal(0, QualificationCommand.Run(args, sw, () => DateTimeOffset.UnixEpoch));
            Assert.Equal(0, QualificationCommand.Run(args, sw));
            Assert.True(File.Exists(Path.Combine(outDir, "QR-0001.html")));
            Assert.True(File.Exists(Path.Combine(outDir, "QR-0002.json")));
            Assert.Contains("QR-0002: PASS", sw.ToString());
            var register = File.ReadAllText(Path.Combine(outDir, "register.json"));
            Assert.Contains("QR-0001", register);
            Assert.Contains("QR-0002", register);

            File.WriteAllText(manifestPath, (Manifest() with { ConfigurationChecksum = "bad" }).ToJson());
            Assert.Equal(1, QualificationCommand.Run(new[] { "--manifest", manifestPath, "--out", outDir }, sw));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Theory]
    [InlineData()]
    [InlineData("--manifest")]
    [InlineData("manifest", "x", "--out", "y")]
    [InlineData("--out", "y")]
    public void Cli_prints_usage_on_bad_arguments(params string[] args)
    {
        var sw = new StringWriter();
        Assert.Equal(2, QualificationCommand.Run(args, sw));
        Assert.Contains("usage", sw.ToString());
    }

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "EquipmentControlSimulator.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root");
    }
}

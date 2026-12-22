using EquipmentSimulator.Core;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.Core.Exceptions;
using EquipmentSimulator.Core.Process;
using EquipmentSimulator.Core.Random;

namespace EquipmentSimulator.Qualification;

/// <summary>
/// Operational Qualification: drives a fresh simulated robot through every
/// operating mode and every limit, with scripted randomness so each outcome
/// is forced and repeatable. Each test compares an observed outcome string
/// with the expected one; an unexpected exception is recorded as the actual
/// value, so a defect fails the test instead of aborting the protocol.
/// </summary>
public static class OperationalQualification
{
    private const double Pass = 0.999999; // a draw above any failure rate below 1
    private const double Fail = 0.0;      // a draw below any positive failure rate

    public static IReadOnlyList<QualificationTestResult> Run(EquipmentOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var noInitFailure = new EquipmentOptions { InitializationFailureRate = 0.0, SensorProfiles = options.SensorProfiles };
        var results = new List<QualificationTestResult>();
        var n = 0;

        void Check(string title, string criterion, string expected, Func<string> observe)
        {
            string actual;
            try
            {
                actual = observe();
            }
            catch (Exception ex)
            {
                actual = $"unexpected {ex.GetType().Name}: {ex.Message}";
            }

            results.Add(new QualificationTestResult($"OQ-{++n:D3}", QualificationPhase.OQ, title, criterion, expected, actual, actual == expected));
        }

        WaferHandlingRobot Robot(params double[] draws) => new(new ScriptedRandomSource(Draws(draws)), noInitFailure);
        WaferHandlingRobot ReadyWithWafer()
        {
            var r = Robot(Pass);
            r.Initialize();
            r.LoadWafer("OQ-W01");
            return r;
        }

        // --- Initialization -------------------------------------------------
        Check("Power-on self-test pass", "Initialize with a passing self-test ends in Ready", "Ready", () =>
        {
            var r = Robot(Pass);
            r.Initialize();
            return r.State.ToString();
        });

        Check("Power-on self-test fail", "A failing self-test ends in Error, not Ready", "Error", () =>
        {
            var r = new WaferHandlingRobot(new ScriptedRandomSource(Fail), new EquipmentOptions { InitializationFailureRate = 0.5, SensorProfiles = options.SensorProfiles });
            r.Initialize();
            return r.State.ToString();
        });

        // --- Wafer handling -------------------------------------------------
        Check("Load wafer", "Load in Ready marks the wafer present with its ID", "present:OQ-W01", () =>
        {
            var r = ReadyWithWafer();
            return $"{(r.WaferPresent ? "present" : "absent")}:{r.CurrentWaferId}";
        });

        Check("Double-load interlock", "Loading onto an occupied handler is refused", "rejected", () =>
            Rejected(() => ReadyWithWafer().LoadWafer("OQ-W02")));

        Check("Unload wafer", "Unload clears wafer presence", "absent", () =>
        {
            var r = ReadyWithWafer();
            r.UnloadWafer();
            return r.WaferPresent ? "present" : "absent";
        });

        Check("No-wafer process interlock", "Starting a process with no wafer is refused", "rejected", () =>
        {
            var r = Robot(Pass);
            r.Initialize();
            return Rejected(() => r.StartProcess(new ProcessRecipe("OQ", 3)));
        });

        Check("Load refused before initialization", "Load in Idle is refused", "rejected", () =>
            Rejected(() => Robot(Pass).LoadWafer("OQ-W01")));

        // --- Processing -----------------------------------------------------
        Check("Recipe runs to completion", "5-step recipe completes all steps and returns to Ready", "completed:5:Ready", () =>
        {
            var r = ReadyWithWafer();
            var outcome = r.RunProcessToCompletion(new ProcessRecipe("OQ-5", 5, 0.01));
            return $"{(outcome.Completed ? "completed" : "aborted")}:{outcome.StepsCompleted}:{r.State}";
        });

        Check("Step failure detection", "A forced failure at step 3 aborts with 2 steps done and Error state", "aborted:2:Error", () =>
        {
            var r = Robot(Pass, Pass, Pass, Fail);
            r.Initialize();
            r.LoadWafer("OQ-W01");
            var outcome = r.RunProcessToCompletion(new ProcessRecipe("OQ-5", 5, 0.5));
            return $"{(outcome.Completed ? "completed" : "aborted")}:{outcome.StepsCompleted}:{r.State}";
        });

        Check("Pause and resume", "Pause enters Paused; Resume returns to Running", "Paused>Running", () =>
        {
            var r = ReadyWithWafer();
            r.StartProcess(new ProcessRecipe("OQ", 3));
            r.Pause();
            var paused = r.State;
            r.Resume();
            return $"{paused}>{r.State}";
        });

        Check("Operator stop", "Stop mid-process returns to Ready with the wafer still present", "Ready:present", () =>
        {
            var r = ReadyWithWafer();
            r.StartProcess(new ProcessRecipe("OQ", 3));
            r.ExecuteNextStep();
            r.StopProcess();
            return $"{r.State}:{(r.WaferPresent ? "present" : "absent")}";
        });

        // --- Emergency stop from every active state ------------------------
        foreach (var from in new[] { EquipmentState.Initializing, EquipmentState.Ready, EquipmentState.Running, EquipmentState.Paused })
        {
            Check($"Emergency stop from {from}", $"E-stop from {from} ends in Error", "Error", () =>
            {
                var r = Robot(Pass);
                DriveTo(r, from);
                r.EmergencyStop();
                return r.State.ToString();
            });
        }

        Check("Emergency stop refused when already safe", "E-stop in Idle is refused (nothing to stop)", "rejected", () =>
            Rejected(() => Robot(Pass).EmergencyStop()));

        // --- Diagnostics and sensor limits ---------------------------------
        Check("Diagnostics in spec", "Configured sensors at nominal pass diagnostics; state unchanged", "passed:Idle", () =>
        {
            var r = new WaferHandlingRobot(new ScriptedRandomSource(Draws(0.5)), options);
            var d = r.RunDiagnostics();
            return $"{(d.Passed ? "passed" : "failed")}:{r.State}";
        });

        foreach (var profile in options.SensorProfiles)
        {
            Check($"Lower limit inclusive: {profile.Name}", "A reading exactly at MinValid is in spec", "passed", () =>
                Diagnose(profile with { }, profile.MinValid));
            Check($"Upper limit inclusive: {profile.Name}", "A reading exactly at MaxValid is in spec", "passed", () =>
                Diagnose(profile, profile.MaxValid));
            Check($"Above upper limit: {profile.Name}", "A reading above MaxValid fails diagnostics and faults the tool", "failed:Error", () =>
            {
                var span = Math.Max(Math.Abs(profile.MaxValid - profile.MinValid), 1e-6);
                return Diagnose(profile, profile.MaxValid + span * 0.01, includeState: true);
            });
            Check($"Below lower limit: {profile.Name}", "A reading below MinValid fails diagnostics and faults the tool", "failed:Error", () =>
            {
                var span = Math.Max(Math.Abs(profile.MaxValid - profile.MinValid), 1e-6);
                return Diagnose(profile, profile.MinValid - span * 0.01, includeState: true);
            });
        }

        Check("Diagnostics refused mid-process", "Diagnostics cannot run while Running", "rejected", () =>
        {
            var r = ReadyWithWafer();
            r.StartProcess(new ProcessRecipe("OQ", 3));
            return Rejected(() => r.RunDiagnostics());
        });

        // --- Recipe limits --------------------------------------------------
        Check("Minimum recipe length", "A 1-step recipe runs and completes", "completed:1", () =>
        {
            var outcome = ReadyWithWafer().RunProcessToCompletion(new ProcessRecipe("OQ-1", 1));
            return $"{(outcome.Completed ? "completed" : "aborted")}:{outcome.StepsCompleted}";
        });

        Check("Zero-step recipe refused", "StepCount = 0 is rejected at definition time", "rejected", () =>
            Rejected(() => _ = new ProcessRecipe("OQ-0", 0)));

        Check("Failure rate above 1 refused", "StepFailureRate > 1 is rejected", "rejected", () =>
            Rejected(() => _ = new ProcessRecipe("OQ-X", 1, 1.01)));

        Check("Failure rate 1.0 always faults", "StepFailureRate = 1 fails the first step", "aborted:0", () =>
        {
            var outcome = ReadyWithWafer().RunProcessToCompletion(new ProcessRecipe("OQ-F", 3, 1.0));
            return $"{(outcome.Completed ? "completed" : "aborted")}:{outcome.StepsCompleted}";
        });

        // --- Maintenance and recovery --------------------------------------
        Check("Fault recovery through maintenance", "Error > Maintenance > Idle, wafer cleared", "Idle:absent", () =>
        {
            var r = ReadyWithWafer();
            r.EmergencyStop();
            r.BeginMaintenance();
            r.CompleteMaintenance();
            return $"{r.State}:{(r.WaferPresent ? "present" : "absent")}";
        });

        Check("No restart from Error without maintenance", "Initialize in Error is refused", "rejected", () =>
        {
            var r = ReadyWithWafer();
            r.EmergencyStop();
            return Rejected(r.Initialize);
        });

        Check("Every state reachable", "All 7 equipment states were entered during OQ", "7/7", () =>
        {
            var seen = new HashSet<EquipmentState>();
            var r = Robot(Pass, Pass, Pass);
            void Note() => seen.Add(r.State);
            Note();
            r.BeginInitialize(); Note();
            r.CompleteInitialize(); Note();
            r.LoadWafer("OQ-W01");
            r.StartProcess(new ProcessRecipe("OQ", 2)); Note();
            r.Pause(); Note();
            r.EmergencyStop(); Note();
            r.BeginMaintenance(); Note();
            return $"{seen.Count}/{Enum.GetValues<EquipmentState>().Length}";
        });

        return results;

        string Diagnose(SensorProfile profile, double value, bool includeState = false)
        {
            var others = options.SensorProfiles.Where(p => p.Name != profile.Name).Select(p => p with { });
            // jitter 0 pins every reading to its nominal, so the reading is exactly `value`.
            var pinned = new SensorProfile(profile.Name, value, 0.0, profile.MinValid, profile.MaxValid);
            var sensors = others.Select(p => new SensorProfile(p.Name, p.Nominal, 0.0, p.MinValid, p.MaxValid)).Append(pinned).ToList();
            var r = new WaferHandlingRobot(new ScriptedRandomSource(Draws(0.5)), new EquipmentOptions { InitializationFailureRate = 0, SensorProfiles = sensors });
            var d = r.RunDiagnostics();
            var verdict = d.Passed ? "passed" : "failed";
            return includeState ? $"{verdict}:{r.State}" : verdict;
        }
    }

    private static void DriveTo(WaferHandlingRobot r, EquipmentState target)
    {
        r.BeginInitialize();
        if (target == EquipmentState.Initializing)
        {
            return;
        }

        r.CompleteInitialize();
        if (target == EquipmentState.Ready)
        {
            return;
        }

        r.LoadWafer("OQ-W01");
        r.StartProcess(new ProcessRecipe("OQ", 3));
        if (target == EquipmentState.Paused)
        {
            r.Pause();
        }
    }

    private static string Rejected(Action action)
    {
        try
        {
            action();
            return "accepted";
        }
        catch (Exception ex) when (ex is EquipmentPreconditionException or ArgumentException)
        {
            return "rejected";
        }
    }

    /// <summary>Pads a short script with passing draws so incidental extra draws never exhaust it.</summary>
    private static double[] Draws(params double[] first)
    {
        var all = new double[first.Length + 64];
        first.CopyTo(all, 0);
        Array.Fill(all, Pass, first.Length, 64);
        return all;
    }
}

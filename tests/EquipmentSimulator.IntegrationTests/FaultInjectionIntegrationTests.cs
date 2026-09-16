using System.Net;
using System.Net.Http.Json;
using EquipmentSimulator.Api.Contracts;
using EquipmentSimulator.Core.Diagnostics;
using EquipmentSimulator.IntegrationTests.Support;
using Xunit;
using CoreEquipmentOptions = EquipmentSimulator.Core.EquipmentOptions;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>
/// Deliberately triggers the simulator's fault-injection paths (a forced
/// process step failure, a sensor forced out of range) through the real HTTP
/// API and verifies the equipment lands in Error, that the fault is visible
/// in the log, and that it is never silently swallowed.
/// </summary>
public class FaultInjectionIntegrationTests
{
    [Fact]
    public async Task StartedProcess_WithGuaranteedStepFailure_TransitionsToError_AndLogsTheFailure()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W-FAULT"));

        var run = await client.PostAsJsonAsync("/api/equipment/process/run", new StartProcessRequest("DOOMED-RECIPE", StepCount: 3, StepFailureRate: 1.0));

        Assert.Equal(HttpStatusCode.OK, run.StatusCode); // the equipment handled the fault gracefully, not a server error
        var outcome = await run.Content.ReadFromJsonAsync<ProcessOutcomeDto>();
        Assert.False(outcome!.Completed);
        Assert.Equal(0, outcome.StepsCompleted);

        var status = await client.GetFromJsonAsync<EquipmentStatusResponse>("/api/equipment/status");
        Assert.Equal("Error", status!.State);

        var log = await client.GetFromJsonAsync<List<LogEntryResponse>>("/api/equipment/log");
        Assert.Contains(log!, e => !e.Success && e.Description.Contains("failed"));
        Assert.Contains(log!, e => e.EventType == "Transition" && e.ToState == "Error");
    }

    [Fact]
    public async Task RunDiagnostics_WithSensorForcedOutOfRange_TransitionsToError_AndReportsWhichSensorFailed()
    {
        var options = new CoreEquipmentOptions
        {
            InitializationFailureRate = 0.0,
            SensorProfiles = new[]
            {
                new SensorProfile("VacuumPressureTorr", nominal: 500.0, jitter: 0.0, minValid: 0.5, maxValid: 2.0)
            }
        };
        using var factory = new EquipmentApiFactory { OptionsOverride = options };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        var response = await client.PostAsync("/api/equipment/diagnostics", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.Content.ReadFromJsonAsync<DiagnosticsResponse>();
        Assert.False(result!.Passed);
        var failedReading = Assert.Single(result.Readings);
        Assert.Equal("VacuumPressureTorr", failedReading.Name);
        Assert.False(failedReading.IsWithinRange);

        var status = await client.GetFromJsonAsync<EquipmentStatusResponse>("/api/equipment/status");
        Assert.Equal("Error", status!.State);
    }

    [Fact]
    public async Task AfterProcessFailure_EquipmentCannotResumeProcessing_UntilMaintenanceCycleCompletes()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W-FAULT"));
        await client.PostAsJsonAsync("/api/equipment/process/run", new StartProcessRequest("DOOMED", 1, 1.0));

        var blockedStart = await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("R2", 1, 0.0));
        Assert.Equal(HttpStatusCode.Conflict, blockedStart.StatusCode);

        await client.PostAsync("/api/equipment/maintenance/begin", null);
        var completeMaintenance = await client.PostAsync("/api/equipment/maintenance/complete", null);
        Assert.Equal(HttpStatusCode.OK, completeMaintenance.StatusCode);

        var reinitialize = await client.PostAsync("/api/equipment/initialize", null);
        Assert.Equal("Ready", (await reinitialize.Content.ReadFromJsonAsync<EquipmentStatusResponse>())!.State);
    }

    private sealed record ProcessOutcomeDto(bool Completed, int StepsCompleted, string? FailureReason);
}

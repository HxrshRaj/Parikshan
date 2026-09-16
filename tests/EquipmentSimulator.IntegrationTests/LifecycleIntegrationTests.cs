using System.Net;
using System.Net.Http.Json;
using EquipmentSimulator.Api.Contracts;
using EquipmentSimulator.IntegrationTests.Support;
using Xunit;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>
/// Drives the equipment end to end purely through real HTTP requests against
/// an in-process copy of the API (no mocking of the robot or its internals),
/// asserting on actual response status codes and JSON bodies at every step.
/// </summary>
public class LifecycleIntegrationTests
{
    [Fact]
    public async Task FreshServer_StatusEndpoint_ReportsIdleWithNoWafer()
    {
        using var factory = new EquipmentApiFactory();
        using var client = factory.CreateClient();

        var status = await client.GetFromJsonAsync<EquipmentStatusResponse>("/api/equipment/status");

        Assert.NotNull(status);
        Assert.Equal("Idle", status!.State);
        Assert.False(status.WaferPresent);
    }

    [Fact]
    public async Task FullHappyPathRun_LoadWaferThroughProcessCompletion_EndsReadyWithFullLog()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();

        var init = await client.PostAsync("/api/equipment/initialize", null);
        AssertOk(init);
        var initStatus = await init.Content.ReadFromJsonAsync<EquipmentStatusResponse>();
        Assert.Equal("Ready", initStatus!.State);

        var load = await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("LOT42-W07"));
        AssertOk(load);
        var loadStatus = await load.Content.ReadFromJsonAsync<EquipmentStatusResponse>();
        Assert.True(loadStatus!.WaferPresent);
        Assert.Equal("LOT42-W07", loadStatus.CurrentWaferId);

        var run = await client.PostAsJsonAsync("/api/equipment/process/run", new StartProcessRequest("PLASMA-ETCH", StepCount: 4, StepFailureRate: 0.0));
        AssertOk(run);
        var outcome = await run.Content.ReadFromJsonAsync<ProcessOutcomeDto>();
        Assert.True(outcome!.Completed);
        Assert.Equal(4, outcome.StepsCompleted);

        var finalStatus = await client.GetFromJsonAsync<EquipmentStatusResponse>("/api/equipment/status");
        Assert.Equal("Ready", finalStatus!.State);

        var log = await client.GetFromJsonAsync<List<LogEntryResponse>>("/api/equipment/log");
        Assert.NotNull(log);
        // 2 init transitions + 1 load operation + 1 running transition + 4 step operations + 1 ready transition.
        Assert.Equal(9, log!.Count);
        Assert.Contains(log, e => e.Description.Contains("LOT42-W07") && e.Success);
    }

    [Fact]
    public async Task PauseResumeThenStop_ReturnsToReadyWithWaferStillLoaded()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();

        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W-PAUSE"));
        await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("RECIPE", StepCount: 5, StepFailureRate: 0.0));
        await client.PostAsync("/api/equipment/process/step", null);

        var pause = await client.PostAsync("/api/equipment/process/pause", null);
        AssertOk(pause);
        Assert.Equal("Paused", (await pause.Content.ReadFromJsonAsync<EquipmentStatusResponse>())!.State);

        var resume = await client.PostAsync("/api/equipment/process/resume", null);
        AssertOk(resume);
        Assert.Equal("Running", (await resume.Content.ReadFromJsonAsync<EquipmentStatusResponse>())!.State);

        var stop = await client.PostAsync("/api/equipment/process/stop", null);
        AssertOk(stop);
        var stopStatus = await stop.Content.ReadFromJsonAsync<EquipmentStatusResponse>();
        Assert.Equal("Ready", stopStatus!.State);
        Assert.True(stopStatus.WaferPresent);
    }

    [Fact]
    public async Task DiagnosticsPassing_WithCenteredSensorProfiles_ReturnsAllReadingsWithinRange()
    {
        var options = new EquipmentSimulator.Core.EquipmentOptions
        {
            InitializationFailureRate = 0.0,
            SensorProfiles = new[]
            {
                new EquipmentSimulator.Core.Diagnostics.SensorProfile("Temp", nominal: 50, jitter: 0, minValid: 40, maxValid: 60)
            }
        };
        using var factory = new EquipmentApiFactory { OptionsOverride = options };
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/equipment/diagnostics", null);

        AssertOk(response);
        var result = await response.Content.ReadFromJsonAsync<DiagnosticsResponse>();
        Assert.True(result!.Passed);
        Assert.All(result.Readings, r => Assert.True(r.IsWithinRange));
    }

    private static void AssertOk(HttpResponseMessage response) =>
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

    private sealed record ProcessOutcomeDto(bool Completed, int StepsCompleted, string? FailureReason);
}

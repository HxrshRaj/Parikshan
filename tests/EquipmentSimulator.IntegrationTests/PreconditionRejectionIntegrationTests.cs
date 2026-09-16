using System.Net;
using System.Net.Http.Json;
using EquipmentSimulator.Api.Contracts;
using EquipmentSimulator.IntegrationTests.Support;
using Xunit;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>
/// Verifies the API maps equipment-rejected commands to 409 Conflict (the
/// equipment understood the request but its current state/preconditions
/// forbid it) rather than a generic error or, worse, silently succeeding.
/// </summary>
public class PreconditionRejectionIntegrationTests
{
    [Fact]
    public async Task StartProcess_BeforeInitializing_ReturnsConflict()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();

        var response = await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("R", 3, 0.0));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.Contains("Ready", error!.Error);
    }

    [Fact]
    public async Task LoadWafer_WhenAlreadyLoaded_ReturnsConflict_AndOriginalWaferUnchanged()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("FIRST"));

        var response = await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("SECOND"));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var status = await client.GetFromJsonAsync<EquipmentStatusResponse>("/api/equipment/status");
        Assert.Equal("FIRST", status!.CurrentWaferId);
    }

    [Fact]
    public async Task StartProcess_WithoutWaferLoaded_ReturnsConflict()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        var response = await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("R", 3, 0.0));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task DoubleInitialize_SecondCallReturnsConflict()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        var response = await client.PostAsync("/api/equipment/initialize", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Pause_WhenNoProcessRunning_ReturnsConflict()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        var response = await client.PostAsync("/api/equipment/process/pause", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task ProcessStep_WhenNoProcessRunning_ReturnsConflict()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        var response = await client.PostAsync("/api/equipment/process/step", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.Content.ReadFromJsonAsync<ErrorResponse>();
        Assert.Contains("Running", error!.Error);
    }

    [Fact]
    public async Task CompleteMaintenance_WithoutBeginningIt_ReturnsConflict()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();

        var response = await client.PostAsync("/api/equipment/maintenance/complete", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }
}

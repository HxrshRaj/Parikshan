using System.Net;
using System.Net.Http.Json;
using EquipmentSimulator.Api.Contracts;
using EquipmentSimulator.IntegrationTests.Support;
using Xunit;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>Verifies malformed request bodies map to 400 Bad Request, not 500 or a silent no-op.</summary>
public class ValidationIntegrationTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task LoadWafer_WithBlankWaferId_ReturnsBadRequest(string waferId)
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        var response = await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest(waferId));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task StartProcess_WithZeroStepCount_ReturnsBadRequest()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W1"));

        var response = await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("R", StepCount: 0, StepFailureRate: 0.0));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData(-0.1)]
    [InlineData(1.5)]
    public async Task StartProcess_WithFailureRateOutsideUnitRange_ReturnsBadRequest(double failureRate)
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W1"));

        var response = await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("R", StepCount: 3, StepFailureRate: failureRate));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task RunProcess_WithZeroStepCount_ReturnsBadRequest()
    {
        // Exercises the /process/run endpoint's ExecuteWithResult error path specifically,
        // as distinct from /process/start's void Execute path covered above.
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W1"));

        var response = await client.PostAsJsonAsync("/api/equipment/process/run", new StartProcessRequest("R", StepCount: 0, StepFailureRate: 0.0));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task StartProcess_WithBlankRecipeId_ReturnsBadRequest()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W1"));

        var response = await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("   ", StepCount: 3, StepFailureRate: 0.0));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}

using System.Net;
using System.Net.Http.Json;
using EquipmentSimulator.Api.Contracts;
using EquipmentSimulator.IntegrationTests.Support;
using Xunit;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>
/// The equipment singleton is shared across every concurrent HTTP request,
/// exactly like a real controller process that owns one connection to one
/// physical device. These tests fire genuinely concurrent requests at the
/// in-process TestServer to prove the robot's internal lock actually
/// serializes commands instead of letting two operators "load a wafer" at
/// the same instant and corrupt shared state.
/// </summary>
public class ConcurrencyIntegrationTests
{
    [Fact]
    public async Task ConcurrentLoadWaferRequests_ExactlyOneSucceeds()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        var tasks = Enumerable.Range(0, 20)
            .Select(i => client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest($"W-{i}")))
            .ToArray();
        var responses = await Task.WhenAll(tasks);

        Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
        Assert.Equal(19, responses.Count(r => r.StatusCode == HttpStatusCode.Conflict));

        var status = await client.GetFromJsonAsync<EquipmentStatusResponse>("/api/equipment/status");
        Assert.True(status!.WaferPresent);
        Assert.StartsWith("W-", status.CurrentWaferId);
    }

    [Fact]
    public async Task ConcurrentProcessSteps_NeverDuplicateOrSkipAStepNumber()
    {
        using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        using var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);
        await client.PostAsJsonAsync("/api/equipment/wafer/load", new LoadWaferRequest("W-CONC"));
        await client.PostAsJsonAsync("/api/equipment/process/start", new StartProcessRequest("R", StepCount: 20, StepFailureRate: 0.0));

        var tasks = Enumerable.Range(0, 20)
            .Select(_ => client.PostAsync("/api/equipment/process/step", null))
            .ToArray();
        var responses = await Task.WhenAll(tasks);

        var stepNumbers = new List<int>();
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var step = await response.Content.ReadFromJsonAsync<ProcessStepDto>();
            stepNumbers.Add(step!.StepNumber);
        }

        var distinctSteps = stepNumbers.Distinct().OrderBy(n => n).ToList();
        Assert.Equal(Enumerable.Range(1, 20), distinctSteps);
    }

    private sealed record ProcessStepDto(int StepNumber, bool Success, DateTimeOffset TimestampUtc);
}

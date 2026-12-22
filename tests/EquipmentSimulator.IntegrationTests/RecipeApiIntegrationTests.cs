using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EquipmentSimulator.IntegrationTests.Support;

namespace EquipmentSimulator.IntegrationTests;

/// <summary>Recipe change management end to end over the real HTTP API.</summary>
public class RecipeApiIntegrationTests
{
    private static object Version(string author, int steps, double temp) =>
        new { author, changeReason = $"set temp {temp}", stepCount = steps, stepFailureRate = 0.0, setpoints = new Dictionary<string, double> { ["ChamberTemperatureC"] = temp } };

    [Fact]
    public async Task Submit_approve_diff_rollback_and_audit()
    {
        await using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        var client = factory.CreateClient();

        var list = await client.GetFromJsonAsync<JsonElement>("/api/recipes");
        Assert.Equal(1, list[0].GetProperty("activeVersion").GetInt32());

        var created = await client.PostAsJsonAsync("/api/recipes/PLASMA-ETCH/versions", Version("alice", 6, 68));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal("/api/recipes/PLASMA-ETCH/versions/2", created.Headers.Location!.ToString());

        // Pending v2 is not live yet; second pending submit refused.
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/recipes/PLASMA-ETCH/versions", Version("alice", 7, 70))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/recipes/PLASMA-ETCH/versions/2/approve", new { reviewer = "alice" })).StatusCode);

        var approved = await client.PostAsJsonAsync("/api/recipes/PLASMA-ETCH/versions/2/approve", new { reviewer = "bob", comment = "ok" });
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal("Active", (await approved.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        var diff = await client.GetFromJsonAsync<JsonElement>("/api/recipes/PLASMA-ETCH/diff?from=1&to=2");
        Assert.Contains(diff.EnumerateArray(), c => c.GetProperty("field").GetString() == "StepCount");

        var rollback = await client.PostAsJsonAsync("/api/recipes/PLASMA-ETCH/rollback", new { toVersion = 1, actor = "carol", reason = "yield drop" });
        Assert.Equal(HttpStatusCode.OK, rollback.StatusCode);

        var versions = await client.GetFromJsonAsync<JsonElement>("/api/recipes/PLASMA-ETCH/versions");
        Assert.Equal("Active", versions[0].GetProperty("status").GetString());
        Assert.Equal("Superseded", versions[1].GetProperty("status").GetString());
        Assert.Equal(1, (await client.GetFromJsonAsync<JsonElement>("/api/recipes/PLASMA-ETCH/versions/1")).GetProperty("version").GetInt32());

        var audit = await client.GetFromJsonAsync<JsonElement>("/api/recipes/audit");
        Assert.True(audit.GetProperty("chainIntact").GetBoolean());
        var actions = audit.GetProperty("entries").EnumerateArray().Select(e => e.GetProperty("action").GetString()).ToList();
        Assert.Equal(new[] { "SUBMIT", "APPROVE", "SUBMIT", "APPROVE", "ROLLBACK" }, actions);
    }

    [Fact]
    public async Task Reject_and_error_status_codes()
    {
        await using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        var client = factory.CreateClient();

        await client.PostAsJsonAsync("/api/recipes/NEW/versions", Version("alice", 3, 60));
        var rejected = await client.PostAsJsonAsync("/api/recipes/NEW/versions/1/reject", new { reviewer = "bob", comment = "temperature too low" });
        Assert.Equal("Rejected", (await rejected.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("status").GetString());

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/recipes/NOPE/versions")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/recipes/NEW/versions/9")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/recipes/BAD/versions", Version("alice", 0, 60))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync("/api/recipes/NEW/rollback", new { toVersion = 1, actor = "x", reason = "y" })).StatusCode);
    }

    [Fact]
    public async Task Run_endpoint_only_runs_approved_recipes()
    {
        await using var factory = new EquipmentApiFactory { OptionsOverride = TestOptions.NeverFailInit() };
        var client = factory.CreateClient();
        await client.PostAsync("/api/equipment/initialize", null);

        // No wafer: interlock -> 409
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsync("/api/recipes/PLASMA-ETCH/run", null)).StatusCode);

        await client.PostAsJsonAsync("/api/equipment/wafer/load", new { waferId = "LOT1-W01" });
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/recipes/UNKNOWN/run", null)).StatusCode);

        var ok = await client.PostAsync("/api/recipes/PLASMA-ETCH/run", null);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Contains("v1", (await ok.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("message").GetString());

        var audit = await client.GetFromJsonAsync<JsonElement>("/api/recipes/audit");
        Assert.Contains(audit.GetProperty("entries").EnumerateArray(), e => e.GetProperty("action").GetString() == "RUN");
    }
}

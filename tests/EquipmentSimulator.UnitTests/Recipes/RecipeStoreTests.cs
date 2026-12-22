using EquipmentSimulator.Core.Recipes;

namespace EquipmentSimulator.UnitTests.Recipes;

public class RecipeStoreTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 22, 8, 0, 0, TimeSpan.Zero);

    private static RecipeContent Content(int steps = 5, double rate = 0.01, double temp = 65) =>
        new(steps, rate, new Dictionary<string, double> { ["ChamberTemperatureC"] = temp });

    private static RecipeStore NewStore()
    {
        var t = T0;
        return new RecipeStore(() => t = t.AddMinutes(1));
    }

    [Fact]
    public void Submit_creates_v1_pending_and_not_runnable()
    {
        var store = NewStore();
        var v1 = store.Submit("ETCH", Content(), "alice", "initial");

        Assert.Equal(1, v1.Version);
        Assert.Equal(RecipeVersionStatus.PendingApproval, v1.Status);
        Assert.Null(store.GetActive("ETCH"));
        Assert.Throws<RecipeChangeException>(() => store.RecordRun("ETCH", "tool", "x"));
    }

    [Fact]
    public void Approve_by_another_person_makes_version_active()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        var approved = store.Approve("ETCH", 1, "bob", "ok");

        Assert.Equal(RecipeVersionStatus.Active, approved.Status);
        Assert.Equal("bob", approved.ReviewedBy);
        Assert.Equal("ok", approved.ReviewComment);
        Assert.NotNull(approved.ReviewedUtc);
        Assert.Equal(1, store.GetActive("ETCH")!.Version);
    }

    [Theory]
    [InlineData("alice")]
    [InlineData("ALICE")]
    public void Author_cannot_approve_own_change(string approver)
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        var ex = Assert.Throws<RecipeChangeException>(() => store.Approve("ETCH", 1, approver));
        Assert.Contains("two-person", ex.Message);
        Assert.Null(store.GetActive("ETCH"));
    }

    [Fact]
    public void Approving_new_version_supersedes_previous_active()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        store.Approve("ETCH", 1, "bob");
        store.Submit("ETCH", Content(temp: 70), "alice", "raise temp");
        store.Approve("ETCH", 2, "bob");

        var history = store.History("ETCH");
        Assert.Equal(RecipeVersionStatus.Superseded, history[0].Status);
        Assert.Equal(RecipeVersionStatus.Active, history[1].Status);
        Assert.Single(history, v => v.Status == RecipeVersionStatus.Active);
    }

    [Fact]
    public void Pending_version_keeps_previous_active_live()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        store.Approve("ETCH", 1, "bob");
        store.Submit("ETCH", Content(temp: 70), "alice", "raise temp");

        Assert.Equal(1, store.GetActive("ETCH")!.Version);
    }

    [Fact]
    public void Only_one_pending_version_at_a_time()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        Assert.Throws<RecipeChangeException>(() => store.Submit("ETCH", Content(temp: 70), "alice", "again"));
    }

    [Fact]
    public void Identical_content_is_refused()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        store.Approve("ETCH", 1, "bob");
        Assert.Throws<RecipeChangeException>(() => store.Submit("ETCH", Content(), "alice", "no-op"));
    }

    [Fact]
    public void Reject_requires_reason_and_never_goes_live()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        Assert.Throws<ArgumentException>(() => store.Reject("ETCH", 1, "bob", " "));
        var rejected = store.Reject("ETCH", 1, "bob", "pressure out of window");

        Assert.Equal(RecipeVersionStatus.Rejected, rejected.Status);
        Assert.Null(store.GetActive("ETCH"));
        Assert.Throws<RecipeChangeException>(() => store.Approve("ETCH", 1, "carol"));
    }

    [Fact]
    public void Rollback_restores_superseded_version()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        store.Approve("ETCH", 1, "bob");
        store.Submit("ETCH", Content(temp: 70), "alice", "raise temp");
        store.Approve("ETCH", 2, "bob");

        var restored = store.Rollback("ETCH", 1, "carol", "yield drop after v2");

        Assert.Equal(1, restored.Version);
        Assert.Equal(RecipeVersionStatus.Active, store.GetVersion("ETCH", 1).Status);
        Assert.Equal(RecipeVersionStatus.Superseded, store.GetVersion("ETCH", 2).Status);
        Assert.Contains(store.AuditEntries, e => e.Action == "ROLLBACK" && e.Details.Contains("from=v2"));
    }

    [Fact]
    public void Rollback_to_pending_rejected_or_active_version_is_refused()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        Assert.Throws<RecipeChangeException>(() => store.Rollback("ETCH", 1, "carol", "x"));
        store.Approve("ETCH", 1, "bob");
        Assert.Throws<RecipeChangeException>(() => store.Rollback("ETCH", 1, "carol", "already active"));
    }

    [Fact]
    public void Unknown_recipe_or_version_throws_key_not_found()
    {
        var store = NewStore();
        Assert.Throws<KeyNotFoundException>(() => store.History("NOPE"));
        Assert.Throws<KeyNotFoundException>(() => store.GetActive("NOPE"));
        store.Submit("ETCH", Content(), "alice", "initial");
        Assert.Throws<KeyNotFoundException>(() => store.GetVersion("ETCH", 9));
    }

    [Theory]
    [InlineData("", "alice", "why")]
    [InlineData("ETCH", "", "why")]
    [InlineData("ETCH", "alice", "")]
    public void Submit_validates_required_text(string id, string author, string reason)
    {
        Assert.Throws<ArgumentException>(() => NewStore().Submit(id, Content(), author, reason));
    }

    [Fact]
    public void Submit_rejects_null_content_and_review_rejects_blank_names()
    {
        var store = NewStore();
        Assert.Throws<ArgumentNullException>(() => store.Submit("ETCH", null!, "alice", "x"));
        store.Submit("ETCH", Content(), "alice", "x");
        Assert.Throws<ArgumentException>(() => store.Approve("ETCH", 1, ""));
        Assert.Throws<ArgumentException>(() => store.Reject("ETCH", 1, "", "r"));
        Assert.Throws<ArgumentException>(() => store.Rollback("ETCH", 1, "", "r"));
        Assert.Throws<ArgumentException>(() => store.Rollback("ETCH", 1, "a", ""));
    }

    [Fact]
    public void RecipeIds_are_sorted_and_diff_reports_changes()
    {
        var store = NewStore();
        store.Submit("ZETA", Content(), "alice", "x");
        store.Submit("ALPHA", Content(), "alice", "x");
        Assert.Equal(new[] { "ALPHA", "ZETA" }, store.RecipeIds);

        store.Approve("ALPHA", 1, "bob");
        store.Submit("ALPHA", Content(steps: 6, temp: 70), "alice", "y");
        var diff = store.Diff("ALPHA", 1, 2);
        Assert.Contains(diff, c => c.Field == "StepCount" && c.OldValue == "5" && c.NewValue == "6");
        Assert.Contains(diff, c => c.Field == "Setpoint.ChamberTemperatureC" && c.Kind == RecipeChangeKind.Modified);
    }

    [Fact]
    public void Every_action_is_audited_and_chain_verifies()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(), "alice", "initial");
        store.Approve("ETCH", 1, "bob");
        store.RecordRun("ETCH", "tool", "completed");
        store.Submit("ETCH", Content(temp: 70), "alice", "raise");
        store.Reject("ETCH", 2, "bob", "no");

        var actions = store.AuditEntries.Select(e => e.Action).ToArray();
        Assert.Equal(new[] { "SUBMIT", "APPROVE", "RUN", "SUBMIT", "REJECT" }, actions);
        Assert.Null(AuditTrail.Verify(store.AuditEntries));
    }

    [Fact]
    public void ToProcessRecipe_carries_version_in_id()
    {
        var store = NewStore();
        store.Submit("ETCH", Content(steps: 3, rate: 0.2), "alice", "x");
        var recipe = store.Approve("ETCH", 1, "bob").ToProcessRecipe();
        Assert.Equal("ETCH@v1", recipe.RecipeId);
        Assert.Equal(3, recipe.StepCount);
        Assert.Equal(0.2, recipe.StepFailureRate);
    }

    [Fact]
    public void Default_clock_and_seed_work()
    {
        var store = RecipeSeed.CreateDefault();
        var active = store.GetActive(RecipeSeed.PlasmaEtch)!;
        Assert.Equal(1, active.Version);
        Assert.True(active.CreatedUtc <= DateTimeOffset.UtcNow);
    }
}

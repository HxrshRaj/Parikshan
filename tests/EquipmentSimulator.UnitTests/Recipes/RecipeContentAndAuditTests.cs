using EquipmentSimulator.Core.Recipes;

namespace EquipmentSimulator.UnitTests.Recipes;

public class RecipeContentAndAuditTests
{
    [Fact]
    public void Checksum_is_independent_of_setpoint_insertion_order()
    {
        var a = new RecipeContent(5, 0.1, new Dictionary<string, double> { ["A"] = 1, ["B"] = 2 });
        var b = new RecipeContent(5, 0.1, new Dictionary<string, double> { ["B"] = 2, ["A"] = 1 });
        Assert.Equal(a.Checksum(), b.Checksum());
        Assert.Equal(a, b);
        Assert.Equal(a.GetHashCode(), b.GetHashCode());
        Assert.Equal(64, a.Checksum().Length);
    }

    [Fact]
    public void Checksum_changes_with_any_field()
    {
        var baseline = new RecipeContent(5, 0.1).Checksum();
        Assert.NotEqual(baseline, new RecipeContent(6, 0.1).Checksum());
        Assert.NotEqual(baseline, new RecipeContent(5, 0.2).Checksum());
        Assert.NotEqual(baseline, new RecipeContent(5, 0.1, new Dictionary<string, double> { ["X"] = 0 }).Checksum());
        Assert.False(new RecipeContent(5, 0.1).Equals(null));
    }

    [Theory]
    [InlineData(0, 0.1)]
    [InlineData(5, -0.1)]
    [InlineData(5, 1.1)]
    public void Invalid_content_is_rejected_like_ProcessRecipe(int steps, double rate)
    {
        Assert.ThrowsAny<ArgumentException>(() => new RecipeContent(steps, rate));
    }

    [Fact]
    public void Diff_reports_added_removed_and_modified_in_order()
    {
        var from = new RecipeContent(5, 0.1, new Dictionary<string, double> { ["Keep"] = 1, ["Gone"] = 2, ["Change"] = 3 });
        var to = new RecipeContent(5, 0.1, new Dictionary<string, double> { ["Keep"] = 1, ["New"] = 4, ["Change"] = 3.5 });
        var diff = RecipeDiff.Compare(from, to);

        Assert.Equal(3, diff.Count);
        Assert.Contains(new RecipeFieldChange("Setpoint.Gone", RecipeChangeKind.Removed, "2", null), diff);
        Assert.Contains(new RecipeFieldChange("Setpoint.New", RecipeChangeKind.Added, null, "4"), diff);
        Assert.Contains(new RecipeFieldChange("Setpoint.Change", RecipeChangeKind.Modified, "3", "3.5"), diff);
        Assert.Empty(RecipeDiff.Compare(from, from));
        Assert.Throws<ArgumentNullException>(() => RecipeDiff.Compare(null!, to));
        Assert.Throws<ArgumentNullException>(() => RecipeDiff.Compare(from, null!));
    }

    private static List<AuditEntry> Chain()
    {
        var trail = new AuditTrail();
        var t = new DateTimeOffset(2026, 12, 22, 0, 0, 0, TimeSpan.Zero);
        trail.Append(t, "alice", "SUBMIT", "ETCH", 1, "a");
        trail.Append(t.AddMinutes(1), "bob", "APPROVE", "ETCH", 1, "b");
        trail.Append(t.AddMinutes(2), "tool", "RUN", "ETCH", null, "c");
        return trail.Entries.ToList();
    }

    [Fact]
    public void Intact_chain_verifies_and_links_hashes()
    {
        var chain = Chain();
        Assert.Null(AuditTrail.Verify(chain));
        Assert.Equal(AuditTrail.GenesisHash, chain[0].PreviousHash);
        Assert.Equal(chain[0].Hash, chain[1].PreviousHash);
        Assert.Null(AuditTrail.Verify(Array.Empty<AuditEntry>()));
        Assert.Throws<ArgumentNullException>(() => AuditTrail.Verify(null!));
    }

    [Fact]
    public void Editing_an_entry_is_detected_at_that_entry()
    {
        var chain = Chain();
        chain[1] = chain[1] with { Actor = "mallory" };
        Assert.Equal(2, AuditTrail.Verify(chain));
    }

    [Fact]
    public void Deleting_an_entry_is_detected()
    {
        var chain = Chain();
        chain.RemoveAt(0);
        Assert.Equal(2, AuditTrail.Verify(chain));
    }

    [Fact]
    public void Relinking_after_edit_is_still_detected_by_hash()
    {
        var chain = Chain();
        chain[2] = chain[2] with { PreviousHash = "f00d" };
        Assert.Equal(3, AuditTrail.Verify(chain));
    }
}

namespace EquipmentSimulator.Core.Recipes;

/// <summary>
/// Recipe change management: every edit creates a new numbered version in
/// <see cref="RecipeVersionStatus.PendingApproval"/>; a second person (the
/// approver must differ from the author) approves it before it becomes the
/// single <see cref="RecipeVersionStatus.Active"/> version; any earlier
/// approved version can be rolled back to; every action goes into a
/// hash-chained <see cref="AuditTrail"/>. In-memory and thread-safe.
/// </summary>
public sealed class RecipeStore
{
    private readonly object _sync = new();
    private readonly Dictionary<string, List<RecipeVersion>> _recipes = new(StringComparer.Ordinal);
    private readonly AuditTrail _audit = new();
    private readonly Func<DateTimeOffset> _clock;

    public RecipeStore(Func<DateTimeOffset>? clock = null)
    {
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public IReadOnlyList<AuditEntry> AuditEntries
    {
        get
        {
            lock (_sync)
            {
                return _audit.Entries.ToList();
            }
        }
    }

    public IReadOnlyList<string> RecipeIds
    {
        get
        {
            lock (_sync)
            {
                return _recipes.Keys.OrderBy(k => k, StringComparer.Ordinal).ToList();
            }
        }
    }

    /// <summary>Creates a new version (v1 for a new recipe) awaiting approval.</summary>
    public RecipeVersion Submit(string recipeId, RecipeContent content, string author, string changeReason)
    {
        RequireText(recipeId, nameof(recipeId));
        RequireText(author, nameof(author));
        RequireText(changeReason, nameof(changeReason));
        ArgumentNullException.ThrowIfNull(content);

        lock (_sync)
        {
            if (!_recipes.TryGetValue(recipeId, out var versions))
            {
                versions = new List<RecipeVersion>();
                _recipes[recipeId] = versions;
            }

            if (versions.Any(v => v.Status == RecipeVersionStatus.PendingApproval))
            {
                throw new RecipeChangeException($"Recipe '{recipeId}' already has a version pending approval; approve or reject it first.");
            }

            var latest = versions.LastOrDefault();
            if (latest is not null && latest.Content.Equals(content))
            {
                throw new RecipeChangeException($"Recipe '{recipeId}' v{latest.Version} already has identical content; nothing to change.");
            }

            var version = new RecipeVersion(
                recipeId, versions.Count + 1, content, content.Checksum(), author, changeReason, _clock(),
                RecipeVersionStatus.PendingApproval, null, null, null);
            versions.Add(version);
            _audit.Append(version.CreatedUtc, author, "SUBMIT", recipeId, version.Version, $"reason='{changeReason}' checksum={version.Checksum}");
            return version;
        }
    }

    /// <summary>Approves a pending version and makes it the live one. The approver must not be the author.</summary>
    public RecipeVersion Approve(string recipeId, int version, string approver, string? comment = null)
    {
        RequireText(approver, nameof(approver));
        lock (_sync)
        {
            var target = GetPending(recipeId, version);
            if (string.Equals(target.Author, approver, StringComparison.OrdinalIgnoreCase))
            {
                throw new RecipeChangeException($"'{approver}' authored v{version} of '{recipeId}' and cannot approve it (two-person rule).");
            }

            var now = _clock();
            DemoteActive(recipeId);
            var approved = target with { Status = RecipeVersionStatus.Active, ReviewedBy = approver, ReviewedUtc = now, ReviewComment = comment };
            Replace(approved);
            _audit.Append(now, approver, "APPROVE", recipeId, version, $"comment='{comment ?? string.Empty}' checksum={approved.Checksum}");
            return approved;
        }
    }

    /// <summary>Rejects a pending version. A reason is required.</summary>
    public RecipeVersion Reject(string recipeId, int version, string reviewer, string reason)
    {
        RequireText(reviewer, nameof(reviewer));
        RequireText(reason, nameof(reason));
        lock (_sync)
        {
            var target = GetPending(recipeId, version);
            var now = _clock();
            var rejected = target with { Status = RecipeVersionStatus.Rejected, ReviewedBy = reviewer, ReviewedUtc = now, ReviewComment = reason };
            Replace(rejected);
            _audit.Append(now, reviewer, "REJECT", recipeId, version, $"reason='{reason}'");
            return rejected;
        }
    }

    /// <summary>
    /// Makes an earlier, previously approved (now superseded) version live again.
    /// Rollback restores known-good content, so it does not need a second approval,
    /// but it is audited with the actor and reason.
    /// </summary>
    public RecipeVersion Rollback(string recipeId, int toVersion, string actor, string reason)
    {
        RequireText(actor, nameof(actor));
        RequireText(reason, nameof(reason));
        lock (_sync)
        {
            var target = GetVersion(recipeId, toVersion);
            if (target.Status != RecipeVersionStatus.Superseded)
            {
                throw new RecipeChangeException($"Can only roll back to a previously approved (Superseded) version; v{toVersion} is {target.Status}.");
            }

            var now = _clock();
            var previousActive = DemoteActive(recipeId);
            var restored = target with { Status = RecipeVersionStatus.Active };
            Replace(restored);
            _audit.Append(now, actor, "ROLLBACK", recipeId, toVersion, $"from=v{previousActive?.Version.ToString() ?? "none"} reason='{reason}'");
            return restored;
        }
    }

    public IReadOnlyList<RecipeVersion> History(string recipeId)
    {
        lock (_sync)
        {
            return GetVersions(recipeId).ToList();
        }
    }

    public RecipeVersion GetVersion(string recipeId, int version)
    {
        lock (_sync)
        {
            return GetVersions(recipeId).FirstOrDefault(v => v.Version == version)
                ?? throw new KeyNotFoundException($"Recipe '{recipeId}' has no version {version}.");
        }
    }

    /// <summary>The live version, or null if the recipe has never been approved.</summary>
    public RecipeVersion? GetActive(string recipeId)
    {
        lock (_sync)
        {
            return GetVersions(recipeId).FirstOrDefault(v => v.Status == RecipeVersionStatus.Active);
        }
    }

    public IReadOnlyList<RecipeFieldChange> Diff(string recipeId, int fromVersion, int toVersion) =>
        RecipeDiff.Compare(GetVersion(recipeId, fromVersion).Content, GetVersion(recipeId, toVersion).Content);

    /// <summary>Records that the live version was used for a run, so the trail shows what actually ran.</summary>
    public RecipeVersion RecordRun(string recipeId, string actor, string details)
    {
        lock (_sync)
        {
            var active = GetActive(recipeId)
                ?? throw new RecipeChangeException($"Recipe '{recipeId}' has no approved, active version; it cannot run.");
            _audit.Append(_clock(), actor, "RUN", recipeId, active.Version, $"{details} checksum={active.Checksum}");
            return active;
        }
    }

    private List<RecipeVersion> GetVersions(string recipeId) =>
        _recipes.TryGetValue(recipeId, out var versions)
            ? versions
            : throw new KeyNotFoundException($"Recipe '{recipeId}' does not exist.");

    private RecipeVersion GetPending(string recipeId, int version)
    {
        var target = GetVersion(recipeId, version);
        if (target.Status != RecipeVersionStatus.PendingApproval)
        {
            throw new RecipeChangeException($"Recipe '{recipeId}' v{version} is {target.Status}, not PendingApproval.");
        }

        return target;
    }

    private RecipeVersion? DemoteActive(string recipeId)
    {
        var active = _recipes[recipeId].FirstOrDefault(v => v.Status == RecipeVersionStatus.Active);
        if (active is not null)
        {
            Replace(active with { Status = RecipeVersionStatus.Superseded });
        }

        return active;
    }

    private void Replace(RecipeVersion updated)
    {
        var list = _recipes[updated.RecipeId];
        list[updated.Version - 1] = updated;
    }

    private static void RequireText(string value, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException($"{name} must not be empty.", name);
        }
    }
}

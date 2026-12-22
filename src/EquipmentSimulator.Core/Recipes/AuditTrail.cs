using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace EquipmentSimulator.Core.Recipes;

/// <summary>
/// One audit record. Each entry stores the SHA-256 of the previous entry, so
/// editing or deleting any past record breaks the chain and
/// <see cref="AuditTrail.Verify"/> reports where. This is tamper-evident, not
/// tamper-proof: anyone who can rewrite the whole list can recompute it. It is
/// not a 21 CFR Part 11 compliant electronic-signature system.
/// </summary>
public sealed record AuditEntry(
    long Sequence,
    DateTimeOffset TimestampUtc,
    string Actor,
    string Action,
    string RecipeId,
    int? Version,
    string Details,
    string PreviousHash,
    string Hash)
{
    internal static string ComputeHash(long sequence, DateTimeOffset timestampUtc, string actor, string action, string recipeId, int? version, string details, string previousHash)
    {
        var text = string.Join(
            "|",
            sequence.ToString(CultureInfo.InvariantCulture),
            timestampUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture),
            actor,
            action,
            recipeId,
            version?.ToString(CultureInfo.InvariantCulture) ?? "-",
            details,
            previousHash);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
    }
}

/// <summary>Append-only, hash-chained audit trail.</summary>
public sealed class AuditTrail
{
    public const string GenesisHash = "0000000000000000000000000000000000000000000000000000000000000000";

    private readonly List<AuditEntry> _entries = new();

    public IReadOnlyList<AuditEntry> Entries => _entries;

    public AuditEntry Append(DateTimeOffset timestampUtc, string actor, string action, string recipeId, int? version, string details)
    {
        var sequence = _entries.Count + 1L;
        var previousHash = _entries.Count == 0 ? GenesisHash : _entries[^1].Hash;
        var hash = AuditEntry.ComputeHash(sequence, timestampUtc, actor, action, recipeId, version, details, previousHash);
        var entry = new AuditEntry(sequence, timestampUtc, actor, action, recipeId, version, details, previousHash, hash);
        _entries.Add(entry);
        return entry;
    }

    /// <summary>Checks the whole chain. Returns the sequence number of the first bad entry, or null when intact.</summary>
    public static long? Verify(IReadOnlyList<AuditEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var expectedPrevious = GenesisHash;
        for (var i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            var recomputed = AuditEntry.ComputeHash(e.Sequence, e.TimestampUtc, e.Actor, e.Action, e.RecipeId, e.Version, e.Details, e.PreviousHash);
            if (e.Sequence != i + 1 || e.PreviousHash != expectedPrevious || e.Hash != recomputed)
            {
                return e.Sequence;
            }

            expectedPrevious = e.Hash;
        }

        return null;
    }
}

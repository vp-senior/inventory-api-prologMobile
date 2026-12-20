using System.Text.Json;
using Inventory.Core;

namespace Inventory.Infrastructure.Caching;

/// <summary>
/// The stored form of a snapshot. Versioned, so a release that changes it reads its own key instead of
/// misreading the previous release's data (both slots share one Redis).
/// </summary>
internal static class SnapshotSerializer
{
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public static string Serialize(InventorySnapshot snapshot) =>
        JsonSerializer.Serialize(
            new StoredSnapshot(
                SchemaVersion,
                snapshot.RetrievedAt,
                [.. snapshot.Records.Select(r => new StoredRecord(r.Id, r.Name, r.Category, r.Price, r.Quantity, r.LastUpdated))]),
            Json);

    /// <summary>
    /// The snapshot, or null when the value is not a complete snapshot of this schema version. Only
    /// this service writes the key, and only after full verification; these checks catch a damaged or
    /// foreign value, they don't verify the dataset again. Bump <see cref="SchemaVersion"/> when the
    /// stored form or the verification rules change, so a release never serves what an older release
    /// accepted.
    /// </summary>
    public static InventorySnapshot? Deserialize(string value)
    {
        StoredSnapshot? stored;
        try
        {
            stored = JsonSerializer.Deserialize<StoredSnapshot>(value, Json);
        }
        catch (JsonException)
        {
            return null;
        }

        if (stored is not { Schema: SchemaVersion, Records: not null }
            || stored.Records.Any(r => r is null || r.Name is null || r.Category is null)
            || stored.Records.DistinctBy(r => r.Id).Count() != stored.Records.Count)
        {
            return null;
        }

        return new InventorySnapshot(
            [.. stored.Records.Select(r => new InventoryRecord(r.Id, r.Name!, r.Category!, r.Price, r.Quantity, r.LastUpdated))],
            stored.RetrievedAt);
    }

    private sealed record StoredSnapshot(int Schema, DateTimeOffset RetrievedAt, List<StoredRecord>? Records);

    private sealed record StoredRecord(int Id, string? Name, string? Category, decimal Price, int Quantity, DateTimeOffset LastUpdated);
}

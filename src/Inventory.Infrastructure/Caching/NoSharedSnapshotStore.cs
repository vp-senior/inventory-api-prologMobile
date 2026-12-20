using Inventory.Core;

namespace Inventory.Infrastructure.Caching;

/// <summary>
/// Used when no Redis endpoint is configured (locally and in tests): nothing is shared, and the
/// process-local single-flight in <see cref="CachedInventoryRecordSource"/> is the only coordination.
/// </summary>
internal sealed class NoSharedSnapshotStore : ISnapshotStore
{
    public Task<InventorySnapshot?> ReadAsync(CancellationToken cancellationToken) => Task.FromResult<InventorySnapshot?>(null);

    public Task WriteAsync(InventorySnapshot snapshot, TimeSpan timeToLive, CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<IAsyncDisposable?> TryClaimRefreshAsync(TimeSpan duration, CancellationToken cancellationToken) =>
        Task.FromResult<IAsyncDisposable?>(NoClaim.Instance);

    private sealed class NoClaim : IAsyncDisposable
    {
        public static readonly NoClaim Instance = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

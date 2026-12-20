using Inventory.Core;

namespace Inventory.Infrastructure.Caching;

/// <summary>
/// Shares verified snapshots between processes: every instance and both deployment slots. A process
/// that starts, restarts or is swapped in reads the snapshot from here in milliseconds instead of
/// collecting it from the upstream again.
///
/// The store is an optimisation, never a reason to fail a request: one that cannot be reached
/// behaves like an empty one, and the caller falls back to the upstream.
/// </summary>
internal interface ISnapshotStore
{
    /// <summary>The stored snapshot, or null when there is none, it cannot be read, or the store is unreachable.</summary>
    Task<InventorySnapshot?> ReadAsync(CancellationToken cancellationToken);

    /// <summary>Stores a verified snapshot for <paramref name="timeToLive"/>. Failures are logged, not thrown.</summary>
    Task WriteAsync(InventorySnapshot snapshot, TimeSpan timeToLive, CancellationToken cancellationToken);

    /// <summary>
    /// Claims the right to refresh the shared snapshot from the upstream for up to
    /// <paramref name="duration"/>, so that two processes don't collect at the same time and compete for
    /// the upstream's rate limit. Returns null while another process holds the claim; disposing the
    /// claim releases it. An unreachable store grants the claim: refreshing twice is better than not at all.
    /// </summary>
    Task<IAsyncDisposable?> TryClaimRefreshAsync(TimeSpan duration, CancellationToken cancellationToken);
}

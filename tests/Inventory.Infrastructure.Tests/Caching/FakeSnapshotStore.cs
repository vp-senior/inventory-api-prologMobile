using Inventory.Core;
using Inventory.Infrastructure.Caching;

namespace Inventory.Infrastructure.Tests.Caching;

/// <summary>An in-memory shared store that records how it was used.</summary>
internal sealed class FakeSnapshotStore : ISnapshotStore
{
    private int _reads;
    private int _claimAttempts;
    private int _claimsReleased;

    public InventorySnapshot? Stored { get; set; }

    public TimeSpan? StoredFor { get; private set; }

    public bool GrantClaims { get; set; } = true;

    public TimeSpan? ClaimDuration { get; private set; }

    public int Reads => Volatile.Read(ref _reads);

    public int ClaimAttempts => Volatile.Read(ref _claimAttempts);

    public int ClaimsReleased => Volatile.Read(ref _claimsReleased);

    public Task<InventorySnapshot?> ReadAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _reads);
        return Task.FromResult(Stored);
    }

    public Task WriteAsync(InventorySnapshot snapshot, TimeSpan timeToLive, CancellationToken cancellationToken)
    {
        Stored = snapshot;
        StoredFor = timeToLive;
        return Task.CompletedTask;
    }

    public Task<IAsyncDisposable?> TryClaimRefreshAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _claimAttempts);
        ClaimDuration = duration;
        return Task.FromResult<IAsyncDisposable?>(GrantClaims ? new Claim(this) : null);
    }

    private sealed class Claim(FakeSnapshotStore store) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            Interlocked.Increment(ref store._claimsReleased);
            return ValueTask.CompletedTask;
        }
    }
}

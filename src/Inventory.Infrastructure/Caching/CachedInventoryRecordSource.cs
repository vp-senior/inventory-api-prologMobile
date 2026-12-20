using Inventory.Core;
using Inventory.Core.Results;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Inventory.Infrastructure.Caching;

/// <summary>
/// Wraps another source so that the expensive upstream collection (about 11 seconds, because of the
/// upstream rate limit) is rarely on a caller's path.
///
/// - A verified dataset is fresh for <see cref="InventoryApiOptions.CacheDuration"/> and is reused as is.
/// - It is shared through <see cref="ISnapshotStore"/> (Redis), so another instance, a restarted
///   process or a newly swapped-in slot starts from it instead of from the upstream.
/// - Once it is no longer fresh, but younger than <see cref="InventoryApiOptions.MaxStaleness"/>, it is
///   still served at once while a fresh one is collected in the background (stale-while-revalidate).
///   Only one process collects at a time: the refresh is claimed in the store first.
/// - Callers wait for the upstream only when no usable dataset exists anywhere.
/// - Failures are never cached, and a failed background refresh leaves the last good dataset in place.
/// - Callers that arrive while a lookup or collection is running share it instead of starting their
///   own, which would only make them compete for the same rate limit.
///
/// Every dataset served here passed the full verification when it was collected, so serving an older
/// one never means serving a partial one; its retrievedAt travels with it.
/// </summary>
internal sealed class CachedInventoryRecordSource(
    IInventoryRecordSource inner,
    ISnapshotStore store,
    IOptions<InventoryApiOptions> options,
    TimeProvider timeProvider,
    ILogger<CachedInventoryRecordSource> logger) : IInventoryRecordSource
{
    private readonly InventoryApiOptions _options = options.Value;
    private readonly Lock _lock = new();

    /// <summary>The newest verified dataset this process knows of, fresh or not.</summary>
    private InventorySnapshot? _latest;

    private Task<Result<InventorySnapshot>>? _lookup;
    private Task<Result<InventorySnapshot>>? _collection;
    private Task? _backgroundRefresh;

    public Task<Result<InventorySnapshot>> GetSnapshotAsync(CancellationToken cancellationToken)
    {
        if (_options.CacheDuration <= TimeSpan.Zero)
        {
            return StartCollection().WaitAsync(cancellationToken);
        }

        Task<Result<InventorySnapshot>> lookup;
        lock (_lock)
        {
            if (_latest is { } latest
                && (IsFresh(latest) || (IsServableWhileRefreshing(latest) && (_backgroundRefresh is not null || _collection is not null))))
            {
                return Task.FromResult(Result<InventorySnapshot>.Success(latest));
            }

            lookup = _lookup ??= LookUpAsync();
        }

        // The shared work is not tied to any one caller: a caller that gives up stops waiting, but the
        // work carries on for the others (and for the cache).
        return lookup.WaitAsync(cancellationToken);
    }

    private async Task<Result<InventorySnapshot>> LookUpAsync()
    {
        // Return to the caller (which is holding the lock) before doing any work.
        await Task.Yield();

        try
        {
            var stored = await store.ReadAsync(CancellationToken.None);
            if (stored is not null && stored.RetrievedAt > timeProvider.GetUtcNow() + AllowedClockSkew)
            {
                // It would count as fresh until that date and never be replaced.
                logger.LogWarning("Ignored the shared inventory snapshot: it claims to be retrieved at {RetrievedAt}, in the future", stored.RetrievedAt);
                stored = null;
            }

            InventorySnapshot? best;
            lock (_lock)
            {
                best = Newer(_latest, stored);
                _latest = best;
            }

            if (best is not null && IsFresh(best))
            {
                if (ReferenceEquals(best, stored))
                {
                    logger.LogInformation(
                        "Inventory snapshot loaded from the shared cache: {RecordCount} records, retrieved {AgeSeconds} s ago",
                        best.Records.Count,
                        (long)Age(best).TotalSeconds);
                }

                return best;
            }

            if (best is not null && IsServableWhileRefreshing(best))
            {
                logger.LogInformation(
                    "Serving an inventory snapshot retrieved {AgeSeconds} s ago while a fresh one is collected in the background",
                    (long)Age(best).TotalSeconds);
                RefreshInBackground();
                return best;
            }

            return await StartCollection();
        }
        finally
        {
            lock (_lock)
            {
                _lookup = null;
            }
        }
    }

    private void RefreshInBackground()
    {
        lock (_lock)
        {
            // Callers skip the lookup while a refresh runs (see GetSnapshotAsync), so only a running
            // foreground collection can make a background one unnecessary.
            if (_collection is null)
            {
                _backgroundRefresh = BackgroundRefreshAsync();
            }
        }
    }

    private async Task BackgroundRefreshAsync()
    {
        await Task.Yield();

        try
        {
            await using var claim = await store.TryClaimRefreshAsync(RefreshClaimDuration, CancellationToken.None);
            if (claim is null)
            {
                logger.LogInformation("Another instance is refreshing the shared inventory snapshot; serving the current one meanwhile");
                return;
            }

            // The outcome is logged by the collection. A failure keeps the current dataset in place.
            await StartCollection();
        }
        catch (Exception exception)
        {
            // Nobody awaits this task, so an unexpected exception (a bug) would otherwise go unseen.
            logger.LogError(exception, "Refreshing the inventory snapshot in the background failed unexpectedly");
        }
        finally
        {
            lock (_lock)
            {
                _backgroundRefresh = null;
            }
        }
    }

    /// <summary>For tests: completes once no background refresh is running.</summary>
    internal Task BackgroundRefreshIdle
    {
        get
        {
            lock (_lock)
            {
                return _backgroundRefresh ?? Task.CompletedTask;
            }
        }
    }

    private Task<Result<InventorySnapshot>> StartCollection()
    {
        lock (_lock)
        {
            return _collection ??= CollectAsync();
        }
    }

    private async Task<Result<InventorySnapshot>> CollectAsync()
    {
        await Task.Yield();

        var started = timeProvider.GetTimestamp();
        try
        {
            using var timeout = new CancellationTokenSource(_options.SnapshotTimeout, timeProvider);

            Result<InventorySnapshot> result;
            try
            {
                result = await inner.GetSnapshotAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested)
            {
                logger.LogError("Collecting the inventory dataset did not finish within {Timeout}", _options.SnapshotTimeout);
                return new InventoryFailure(InventoryFailureKind.Timeout, "The inventory data could not be collected from the inventory API in time.");
            }

            var elapsedMs = (long)timeProvider.GetElapsedTime(started).TotalMilliseconds;
            if (!result.IsSuccess)
            {
                logger.LogWarning(
                    "Inventory snapshot refresh failed after {ElapsedMs} ms: {FailureKind}: {FailureMessage}",
                    elapsedMs,
                    result.Failure.Kind,
                    result.Failure.Message);
                return result;
            }

            logger.LogInformation(
                "Inventory snapshot refreshed from the upstream: {RecordCount} records in {ElapsedMs} ms, reused for {CacheDuration}",
                result.Value.Records.Count,
                elapsedMs,
                _options.CacheDuration);

            if (_options.CacheDuration > TimeSpan.Zero)
            {
                lock (_lock)
                {
                    _latest = Newer(_latest, result.Value);
                }

                await store.WriteAsync(result.Value, StoredFor, CancellationToken.None);
            }

            return result;
        }
        finally
        {
            lock (_lock)
            {
                _collection = null;
            }
        }
    }

    /// <summary>Clocks of different instances may disagree by this much.</summary>
    private static readonly TimeSpan AllowedClockSkew = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Outlasts the collection (which gives up after SnapshotTimeout) and the write after it, so the
    /// claim doesn't expire while the refresh is still running and let a second instance start one.
    /// </summary>
    internal TimeSpan RefreshClaimDuration => _options.SnapshotTimeout + TimeSpan.FromSeconds(30);

    /// <summary>Kept in the shared store for as long as any process could still serve it.</summary>
    private TimeSpan StoredFor => _options.MaxStaleness > _options.CacheDuration ? _options.MaxStaleness : _options.CacheDuration;

    private TimeSpan Age(InventorySnapshot snapshot) => timeProvider.GetUtcNow() - snapshot.RetrievedAt;

    private bool IsFresh(InventorySnapshot snapshot) => Age(snapshot) < _options.CacheDuration;

    private bool IsServableWhileRefreshing(InventorySnapshot snapshot) => Age(snapshot) < _options.MaxStaleness;

    private static InventorySnapshot? Newer(InventorySnapshot? a, InventorySnapshot? b) =>
        a is null ? b
        : b is null ? a
        : b.RetrievedAt > a.RetrievedAt ? b : a;
}

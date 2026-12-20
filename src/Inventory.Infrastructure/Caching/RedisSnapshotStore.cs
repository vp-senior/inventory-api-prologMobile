using Inventory.Core;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Inventory.Infrastructure.Caching;

/// <summary>
/// The shared snapshot in Redis: one string key holding the serialized snapshot, plus a lock key for
/// the refresh claim. Every Redis failure is logged and turned into "nothing stored" (or, for the
/// claim, "go ahead"), so Redis being down costs speed, never correctness.
/// </summary>
internal sealed class RedisSnapshotStore(
    IRedisDatabaseSource redis,
    IOptions<RedisCacheOptions> options,
    ILogger<RedisSnapshotStore> logger) : ISnapshotStore
{
    private readonly RedisKey _snapshotKey = options.Value.KeyPrefix + "snapshot:v" + SnapshotSerializer.SchemaVersion;
    private readonly RedisKey _claimKey = options.Value.KeyPrefix + "snapshot:v" + SnapshotSerializer.SchemaVersion + ":refresh-claim";

    public async Task<InventorySnapshot?> ReadAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (await redis.GetDatabaseAsync(cancellationToken) is not { } database)
            {
                return null;
            }

            var value = await database.StringGetAsync(_snapshotKey);
            if (value.IsNullOrEmpty)
            {
                return null;
            }

            var snapshot = SnapshotSerializer.Deserialize(value.ToString());
            if (snapshot is null)
            {
                logger.LogWarning("Ignored the snapshot stored in Redis under {Key}: it is not a complete snapshot of schema {Schema}", _snapshotKey.ToString(), SnapshotSerializer.SchemaVersion);
            }

            return snapshot;
        }
        catch (Exception exception) when (IsRedisFailure(exception))
        {
            logger.LogWarning(exception, "Could not read the shared snapshot from Redis; falling back to the local cache and the upstream");
            return null;
        }
    }

    public async Task WriteAsync(InventorySnapshot snapshot, TimeSpan timeToLive, CancellationToken cancellationToken)
    {
        try
        {
            if (await redis.GetDatabaseAsync(cancellationToken) is not { } database)
            {
                return;
            }

            await database.StringSetAsync(_snapshotKey, SnapshotSerializer.Serialize(snapshot), timeToLive);
        }
        catch (Exception exception) when (IsRedisFailure(exception))
        {
            logger.LogWarning(exception, "Could not write the shared snapshot to Redis; other instances will collect their own");
        }
    }

    public async Task<IAsyncDisposable?> TryClaimRefreshAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        var token = Guid.NewGuid().ToString("N");
        try
        {
            if (await redis.GetDatabaseAsync(cancellationToken) is not { } database)
            {
                return Unclaimed.Instance;
            }

            return await database.LockTakeAsync(_claimKey, token, duration)
                ? new Claim(database, _claimKey, token, logger)
                : null;
        }
        catch (Exception exception) when (IsRedisFailure(exception))
        {
            logger.LogWarning(exception, "Could not claim the snapshot refresh in Redis; refreshing without a claim");
            return Unclaimed.Instance;
        }
    }

    private static bool IsRedisFailure(Exception exception) => exception is RedisException or TimeoutException;

    private sealed class Claim(IDatabase database, RedisKey key, string token, ILogger logger) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                // Releases only our own claim: if it expired and someone else took it, theirs stays.
                await database.LockReleaseAsync(key, token);
            }
            catch (Exception exception) when (IsRedisFailure(exception))
            {
                logger.LogWarning(exception, "Could not release the snapshot refresh claim; it expires on its own");
            }
        }
    }

    private sealed class Unclaimed : IAsyncDisposable
    {
        public static readonly Unclaimed Instance = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}

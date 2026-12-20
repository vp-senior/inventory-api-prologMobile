using StackExchange.Redis;

namespace Inventory.Infrastructure.Caching;

/// <summary>Hands out the Redis database, or null while Redis cannot be reached.</summary>
internal interface IRedisDatabaseSource
{
    Task<IDatabase?> GetDatabaseAsync(CancellationToken cancellationToken);
}

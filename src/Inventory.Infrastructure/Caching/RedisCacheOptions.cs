namespace Inventory.Infrastructure.Caching;

/// <summary>
/// The shared snapshot store, bound from the "Redis" configuration section. Without an
/// <see cref="Endpoint"/> nothing is shared and each process keeps its own cache.
/// </summary>
public sealed class RedisCacheOptions
{
    public const string SectionName = "Redis";

    /// <summary>host:port of the Redis database. The service signs in with its Azure identity; there is no password.</summary>
    public string Endpoint { get; set; } = string.Empty;

    /// <summary>Prefix for every key, so the database can be shared with other applications.</summary>
    public string KeyPrefix { get; set; } = "inventory:";

    /// <summary>After a failed connection attempt, how long to behave as if there were no Redis before trying again.</summary>
    public TimeSpan ReconnectDelay { get; set; } = TimeSpan.FromSeconds(30);
}

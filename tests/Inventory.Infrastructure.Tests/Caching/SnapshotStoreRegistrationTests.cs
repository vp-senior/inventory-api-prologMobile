using Inventory.Infrastructure.Caching;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Inventory.Infrastructure.Tests.Caching;

public class SnapshotStoreRegistrationTests
{
    [Fact]
    public async Task Keeps_the_dataset_in_process_when_no_redis_endpoint_is_configured()
    {
        Assert.IsType<NoSharedSnapshotStore>(await StoreFor(new Dictionary<string, string?>()));
    }

    [Fact]
    public async Task Shares_the_dataset_through_redis_when_an_endpoint_is_configured()
    {
        Assert.IsType<RedisSnapshotStore>(await StoreFor(new Dictionary<string, string?> { ["Redis:Endpoint"] = "redis.test:10000" }));
    }

    private static async Task<ISnapshotStore> StoreFor(Dictionary<string, string?> settings)
    {
        settings["InventoryApi:BaseUrl"] = "https://inventory.test/";
        settings["InventoryApi:ApiKey"] = "test-key";
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(settings).Build();
        // Async disposal, as the host does: the Redis connection only closes asynchronously.
        await using var provider = new ServiceCollection().AddLogging().AddInventoryInfrastructure(configuration).BuildServiceProvider();
        return provider.GetRequiredService<ISnapshotStore>();
    }
}

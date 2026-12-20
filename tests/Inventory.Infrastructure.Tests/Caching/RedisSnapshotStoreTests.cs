using Inventory.Core;
using Inventory.Infrastructure.Caching;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Inventory.Infrastructure.Tests.Caching;

public class RedisSnapshotStoreTests
{
    private const string SnapshotKey = "inventory:snapshot:v1";

    private static readonly InventorySnapshot Dataset = new(
        [
            new InventoryRecord(7, "Desk Lamp", " home  & kitchen", 19.99m, 3, new DateTimeOffset(2026, 9, 23, 17, 5, 0, TimeSpan.Zero)),
            new InventoryRecord(8, "Toy Car", "TOYS", 0.10m, 0, new DateTimeOffset(2026, 9, 1, 0, 0, 0, TimeSpan.Zero)),
        ],
        new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));

    private readonly (IDatabase Database, FakeRedisDatabase Fake) _redis = FakeRedisDatabase.Create();

    [Fact]
    public async Task Stores_a_dataset_and_reads_it_back_unchanged()
    {
        var store = CreateStore();

        await store.WriteAsync(Dataset, TimeSpan.FromHours(1), CancellationToken.None);
        var read = await store.ReadAsync(CancellationToken.None);

        Assert.NotNull(read);
        Assert.Equal(Dataset.RetrievedAt, read.RetrievedAt);
        Assert.Equal(Dataset.Records, read.Records);
    }

    [Fact]
    public async Task Reads_nothing_instead_of_failing_when_redis_is_unreachable()
    {
        var store = CreateStore();
        await store.WriteAsync(Dataset, TimeSpan.FromHours(1), CancellationToken.None);
        _redis.Fake.Unreachable = true;

        Assert.Null(await store.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Skips_the_write_instead_of_failing_when_redis_is_unreachable()
    {
        _redis.Fake.Unreachable = true;

        await CreateStore().WriteAsync(Dataset, TimeSpan.FromHours(1), CancellationToken.None);
    }

    [Fact]
    public async Task Behaves_as_empty_while_there_is_no_connection()
    {
        var store = CreateStore(connected: false);

        Assert.Null(await store.ReadAsync(CancellationToken.None));
        Assert.NotNull(await store.TryClaimRefreshAsync(TimeSpan.FromSeconds(90), CancellationToken.None));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("{\"schema\":2,\"retrievedAt\":\"2026-12-20T09:00:00Z\",\"records\":[]}")]
    [InlineData("{\"schema\":1,\"retrievedAt\":\"2026-12-20T09:00:00Z\"}")]
    [InlineData("{\"schema\":1,\"retrievedAt\":\"2026-12-20T09:00:00Z\",\"records\":[null]}")]
    [InlineData("{\"schema\":1,\"retrievedAt\":\"2026-12-20T09:00:00Z\",\"records\":[{\"id\":1,\"category\":\"Toys\",\"price\":1,\"quantity\":1,\"lastUpdated\":\"2026-12-20T09:00:00Z\"}]}")]
    [InlineData("{\"schema\":1,\"retrievedAt\":\"2026-12-20T09:00:00Z\",\"records\":[{\"id\":1,\"name\":\"Ball\",\"price\":1,\"quantity\":1,\"lastUpdated\":\"2026-12-20T09:00:00Z\"}]}")]
    [InlineData("{\"schema\":1,\"retrievedAt\":\"2026-12-20T09:00:00Z\",\"records\":[{\"id\":1,\"name\":\"Ball\",\"category\":\"Toys\",\"price\":1,\"quantity\":1,\"lastUpdated\":\"2026-12-20T09:00:00Z\"},{\"id\":1,\"name\":\"Kite\",\"category\":\"Toys\",\"price\":2,\"quantity\":1,\"lastUpdated\":\"2026-12-20T09:00:00Z\"}]}")]
    public async Task Ignores_a_stored_value_that_is_not_a_complete_dataset(string stored)
    {
        _redis.Fake.Values[SnapshotKey] = stored;

        Assert.Null(await CreateStore().ReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Grants_the_refresh_claim_to_one_process_at_a_time()
    {
        var first = CreateStore();
        var second = CreateStore();

        var claim = await first.TryClaimRefreshAsync(TimeSpan.FromSeconds(90), CancellationToken.None);
        var refused = await second.TryClaimRefreshAsync(TimeSpan.FromSeconds(90), CancellationToken.None);
        await claim!.DisposeAsync();
        var afterRelease = await second.TryClaimRefreshAsync(TimeSpan.FromSeconds(90), CancellationToken.None);

        Assert.NotNull(claim);
        Assert.Null(refused);
        Assert.NotNull(afterRelease);
    }

    [Fact]
    public async Task Grants_the_refresh_claim_when_redis_is_unreachable()
    {
        _redis.Fake.Unreachable = true;

        Assert.NotNull(await CreateStore().TryClaimRefreshAsync(TimeSpan.FromSeconds(90), CancellationToken.None));
    }

    [Fact]
    public async Task Treats_a_failing_connection_as_an_empty_store()
    {
        var store = new RedisSnapshotStore(
            new ThrowingDatabaseSource(),
            Options.Create(new RedisCacheOptions { Endpoint = "redis.test:10000" }),
            NullLogger<RedisSnapshotStore>.Instance);

        Assert.Null(await store.ReadAsync(CancellationToken.None));
        await store.WriteAsync(Dataset, TimeSpan.FromHours(1), CancellationToken.None);
        Assert.NotNull(await store.TryClaimRefreshAsync(TimeSpan.FromSeconds(90), CancellationToken.None));
    }

    private RedisSnapshotStore CreateStore(bool connected = true) =>
        new(
            new FixedDatabaseSource(connected ? _redis.Database : null),
            Options.Create(new RedisCacheOptions { Endpoint = "redis.test:10000" }),
            NullLogger<RedisSnapshotStore>.Instance);

    private sealed class ThrowingDatabaseSource : IRedisDatabaseSource
    {
        public Task<IDatabase?> GetDatabaseAsync(CancellationToken cancellationToken) =>
            throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "No connection is available.", null, CommandStatus.Unknown);
    }

    private sealed class FixedDatabaseSource(IDatabase? database) : IRedisDatabaseSource
    {
        public Task<IDatabase?> GetDatabaseAsync(CancellationToken cancellationToken) => Task.FromResult(database);
    }
}

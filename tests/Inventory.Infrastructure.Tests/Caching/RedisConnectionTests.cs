using System.Reflection;
using Inventory.Infrastructure.Caching;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using StackExchange.Redis;

namespace Inventory.Infrastructure.Tests.Caching;

public class RedisConnectionTests
{
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 20, 9, 0, 0, TimeSpan.Zero));
    private int _attempts;

    [Fact]
    public async Task Hands_out_the_database_once_connected()
    {
        var connection = CreateConnection(_ => Task.FromResult(FakeMultiplexer.Create(connected: true)));

        Assert.NotNull(await connection.GetDatabaseAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Reports_redis_as_absent_while_the_connection_is_down()
    {
        var connection = CreateConnection(_ => Task.FromResult(FakeMultiplexer.Create(connected: false)));

        Assert.Null(await connection.GetDatabaseAsync(CancellationToken.None));
        Assert.Null(await connection.GetDatabaseAsync(CancellationToken.None));
        Assert.Equal(1, _attempts);
    }

    [Fact]
    public async Task Waits_for_the_reconnect_delay_before_trying_to_connect_again()
    {
        var connection = CreateConnection(_ => throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "down", null, CommandStatus.Unknown));

        await connection.GetDatabaseAsync(CancellationToken.None);
        _time.Advance(TimeSpan.FromSeconds(29));
        await connection.GetDatabaseAsync(CancellationToken.None);
        var attemptsWithinDelay = _attempts;
        _time.Advance(TimeSpan.FromSeconds(1));
        await connection.GetDatabaseAsync(CancellationToken.None);

        Assert.Equal(1, attemptsWithinDelay);
        Assert.Equal(2, _attempts);
    }

    [Fact]
    public async Task Treats_any_failure_to_connect_as_redis_being_absent()
    {
        var connection = CreateConnection(_ => throw new InvalidOperationException("unexpected"));

        Assert.Null(await connection.GetDatabaseAsync(CancellationToken.None));
    }

    private RedisConnection CreateConnection(Func<CancellationToken, Task<IConnectionMultiplexer>> connect) =>
        new(
            token =>
            {
                _attempts++;
                return connect(token);
            },
            Options.Create(new RedisCacheOptions { Endpoint = "redis.test:10000", ReconnectDelay = TimeSpan.FromSeconds(30) }),
            _time,
            NullLogger<RedisConnection>.Instance);

    /// <summary>The few multiplexer members the connection uses.</summary>
    public class FakeMultiplexer : DispatchProxy
    {
        private bool _connected;

        public static IConnectionMultiplexer Create(bool connected)
        {
            var multiplexer = Create<IConnectionMultiplexer, FakeMultiplexer>();
            ((FakeMultiplexer)(object)multiplexer)._connected = connected;
            return multiplexer;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "get_IsConnected" => _connected,
            nameof(IConnectionMultiplexer.GetDatabase) => FakeRedisDatabase.Create().Database,
            nameof(IAsyncDisposable.DisposeAsync) => ValueTask.CompletedTask,
            _ => throw new NotSupportedException("The fake does not implement " + method?.Name),
        };
    }
}

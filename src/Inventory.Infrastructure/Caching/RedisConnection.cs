using Azure.Identity;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Inventory.Infrastructure.Caching;

/// <summary>
/// One connection to Redis for the whole process, opened on first use. It signs in with the app's
/// Azure identity (managed identity on App Service) instead of an access key, the same way the app
/// reads Key Vault.
///
/// Redis is an optimisation, so this never makes a caller wait for it or fail because of it: while
/// the connection is down it reports Redis as absent (the multiplexer keeps reconnecting in the
/// background), and after a failed attempt to open it, it reports Redis as absent for
/// <see cref="RedisCacheOptions.ReconnectDelay"/> before trying again.
/// </summary>
internal sealed class RedisConnection : IRedisDatabaseSource, IAsyncDisposable
{
    private readonly Func<CancellationToken, Task<IConnectionMultiplexer>> _connect;
    private readonly RedisCacheOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<RedisConnection> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnectionMultiplexer? _connection;
    private long _nextAttemptUtcTicks;

    public RedisConnection(IOptions<RedisCacheOptions> options, TimeProvider timeProvider, ILogger<RedisConnection> logger)
        : this(_ => ConnectToAzureAsync(options.Value), options, timeProvider, logger)
    {
    }

    internal RedisConnection(
        Func<CancellationToken, Task<IConnectionMultiplexer>> connect,
        IOptions<RedisCacheOptions> options,
        TimeProvider timeProvider,
        ILogger<RedisConnection> logger)
    {
        _connect = connect;
        _options = options.Value;
        _timeProvider = timeProvider;
        _logger = logger;
    }

    public async Task<IDatabase?> GetDatabaseAsync(CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _connection) is { } open)
        {
            return Usable(open);
        }

        if (WaitingToRetry())
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_connection is not null)
            {
                return Usable(_connection);
            }

            if (WaitingToRetry())
            {
                return null;
            }

            try
            {
                var connection = await _connect(cancellationToken);
                Volatile.Write(ref _connection, connection);
                _logger.LogInformation("Opened the Redis connection for the shared inventory snapshot (connected: {Connected})", connection.IsConnected);
                return Usable(connection);
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // Whatever went wrong (network, sign-in, configuration), the service works without Redis.
                Interlocked.Exchange(ref _nextAttemptUtcTicks, (_timeProvider.GetUtcNow() + _options.ReconnectDelay).UtcTicks);
                _logger.LogWarning(
                    exception,
                    "Could not open the Redis connection; continuing without the shared snapshot and trying again after {ReconnectDelay}",
                    _options.ReconnectDelay);
                return null;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        _gate.Dispose();
    }

    /// <summary>
    /// A disconnected multiplexer would make every command wait for its timeout, so while it is
    /// reconnecting, Redis counts as absent.
    /// </summary>
    private static IDatabase? Usable(IConnectionMultiplexer connection) => connection.IsConnected ? connection.GetDatabase() : null;

    private bool WaitingToRetry() => _timeProvider.GetUtcNow().UtcTicks < Interlocked.Read(ref _nextAttemptUtcTicks);

    private static async Task<IConnectionMultiplexer> ConnectToAzureAsync(RedisCacheOptions options)
    {
        var configuration = ConfigurationOptions.Parse(options.Endpoint);
        configuration.Ssl = true;
        // Start even if Redis is down; the multiplexer keeps reconnecting in the background.
        configuration.AbortOnConnectFail = false;
        configuration.ConnectTimeout = 5000;
        configuration.AsyncTimeout = 2000;
        configuration.SyncTimeout = 2000;
        await configuration.ConfigureForAzureWithTokenCredentialAsync(new DefaultAzureCredential());
        return await ConnectionMultiplexer.ConnectAsync(configuration);
    }
}

using System.Reflection;
using StackExchange.Redis;

namespace Inventory.Infrastructure.Tests.Caching;

/// <summary>
/// An in-memory stand-in for the few Redis commands the store uses, built with the framework's
/// DispatchProxy (IDatabase has hundreds of members). Any other command fails the test.
/// </summary>
public class FakeRedisDatabase : DispatchProxy
{
    public Dictionary<string, string> Values { get; } = [];

    /// <summary>When set, every command fails the way StackExchange.Redis does when Redis is down.</summary>
    public bool Unreachable { get; set; }

    public static (IDatabase Database, FakeRedisDatabase Fake) Create()
    {
        var database = Create<IDatabase, FakeRedisDatabase>();
        return (database, (FakeRedisDatabase)(object)database);
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(args);

        if (Unreachable)
        {
            throw new RedisConnectionException(ConnectionFailureType.UnableToConnect, CommandFlags.None, "No connection is available.", null, CommandStatus.Unknown);
        }

        var key = ((RedisKey)args[0]!).ToString();
        switch (method.Name)
        {
            case nameof(IDatabase.StringGetAsync):
                return Task.FromResult(Values.TryGetValue(key, out var value) ? (RedisValue)value : RedisValue.Null);
            case nameof(IDatabase.StringSetAsync):
                Values[key] = ((RedisValue)args[1]!).ToString();
                return Task.FromResult(true);
            case nameof(IDatabase.LockTakeAsync):
                return Task.FromResult(Values.TryAdd(key, ((RedisValue)args[1]!).ToString()));
            case nameof(IDatabase.LockReleaseAsync):
                var released = Values.TryGetValue(key, out var holder) && holder == ((RedisValue)args[1]!).ToString() && Values.Remove(key);
                return Task.FromResult(released);
            default:
                throw new NotSupportedException("The fake does not implement " + method.Name);
        }
    }
}

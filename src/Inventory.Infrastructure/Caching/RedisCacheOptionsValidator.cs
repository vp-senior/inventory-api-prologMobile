using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace Inventory.Infrastructure.Caching;

/// <summary>Rejects a Redis configuration that could never work, at startup rather than on first use.</summary>
internal sealed class RedisCacheOptionsValidator : IValidateOptions<RedisCacheOptions>
{
    public ValidateOptionsResult Validate(string? name, RedisCacheOptions options)
    {
        var errors = new List<string>();

        if (!string.IsNullOrWhiteSpace(options.Endpoint))
        {
            try
            {
                if (ConfigurationOptions.Parse(options.Endpoint).EndPoints.Count == 0)
                {
                    errors.Add("Redis:Endpoint must name a host and port, such as name.region.redis.azure.net:10000.");
                }
            }
            catch (ArgumentException)
            {
                errors.Add("Redis:Endpoint must name a host and port, such as name.region.redis.azure.net:10000.");
            }
        }

        if (string.IsNullOrWhiteSpace(options.KeyPrefix))
        {
            errors.Add("Redis:KeyPrefix must not be empty.");
        }

        if (options.ReconnectDelay < TimeSpan.Zero)
        {
            errors.Add("Redis:ReconnectDelay must not be negative.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

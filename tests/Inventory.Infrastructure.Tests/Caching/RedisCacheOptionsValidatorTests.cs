using Inventory.Infrastructure.Caching;

namespace Inventory.Infrastructure.Tests.Caching;

public class RedisCacheOptionsValidatorTests
{
    private readonly RedisCacheOptionsValidator _validator = new();

    [Theory]
    [InlineData("")]
    [InlineData("redis.test:10000")]
    public void Accepts_no_endpoint_or_a_host_and_port(string endpoint)
    {
        Assert.True(_validator.Validate(null, new RedisCacheOptions { Endpoint = endpoint }).Succeeded);
    }

    [Theory]
    [InlineData("ssl=true")]
    [InlineData("redis.test:10000,ssl=maybe")]
    public void Rejects_an_endpoint_without_a_host(string endpoint)
    {
        Assert.Contains("Redis:Endpoint", _validator.Validate(null, new RedisCacheOptions { Endpoint = endpoint }).FailureMessage);
    }

    [Fact]
    public void Rejects_an_empty_key_prefix()
    {
        Assert.Contains("Redis:KeyPrefix", _validator.Validate(null, new RedisCacheOptions { KeyPrefix = " " }).FailureMessage);
    }

    [Fact]
    public void Rejects_a_negative_reconnect_delay()
    {
        Assert.Contains("Redis:ReconnectDelay", _validator.Validate(null, new RedisCacheOptions { ReconnectDelay = TimeSpan.FromSeconds(-1) }).FailureMessage);
    }
}

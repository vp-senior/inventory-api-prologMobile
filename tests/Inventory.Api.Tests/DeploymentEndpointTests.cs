using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace Inventory.Api.Tests;

public class DeploymentEndpointTests(InventoryApiFactory factory) : IClassFixture<InventoryApiFactory>
{
    private const string Endpoint = "/api/deployment";

    [Fact]
    public async Task Reports_the_slot_it_was_configured_with()
    {
        var client = factory.WithWebHostBuilder(builder => builder.UseSetting("Deployment:Slot", "staging")).CreateClient();

        using var body = await GetJson(client);

        Assert.Equal("staging", body.RootElement.GetProperty("slot").GetString());
    }

    [Fact]
    public async Task Reports_a_local_slot_when_none_is_configured()
    {
        using var body = await GetJson(factory.CreateClient());

        Assert.Equal("local", body.RootElement.GetProperty("slot").GetString());
    }

    [Fact]
    public async Task Reports_the_version_and_commit_the_build_was_stamped_with()
    {
        var stamped = typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

        using var body = await GetJson(factory.CreateClient());

        var version = body.RootElement.GetProperty("version").GetString();
        var commit = body.RootElement.GetProperty("commit").GetString();
        Assert.Equal(stamped, commit is null ? version : $"{version}+{commit}");
        Assert.DoesNotContain("+", version);
    }

    [Fact]
    public async Task Reports_the_environment_it_runs_in()
    {
        var client = factory.WithWebHostBuilder(builder => builder.UseEnvironment("Production")).CreateClient();

        using var body = await GetJson(client);

        Assert.Equal("Production", body.RootElement.GetProperty("environment").GetString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Reports_an_unknown_version_rather_than_failing_when_the_build_stamped_none(string? stamped)
    {
        var (version, commit) = Inventory.Api.Deployment.DeploymentInfo.ParseInformationalVersion(stamped);

        Assert.Equal("unknown", version);
        Assert.Null(commit);
    }

    [Theory]
    [InlineData("1.1.0+abc123", "1.1.0", "abc123")]
    [InlineData("1.1.0", "1.1.0", null)]
    public void Separates_the_commit_from_the_version(string stamped, string expectedVersion, string? expectedCommit)
    {
        var (version, commit) = Inventory.Api.Deployment.DeploymentInfo.ParseInformationalVersion(stamped);

        Assert.Equal(expectedVersion, version);
        Assert.Equal(expectedCommit, commit);
    }

    private static async Task<JsonDocument> GetJson(HttpClient client)
    {
        var response = await client.GetAsync(Endpoint);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
    }
}

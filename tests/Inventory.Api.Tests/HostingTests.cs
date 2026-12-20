using System.Net;
using Microsoft.AspNetCore.Hosting;

namespace Inventory.Api.Tests;

/// <summary>What App Service and the browser front end rely on: health probe, CORS, telemetry switch.</summary>
public class HostingTests(InventoryApiFactory factory) : IClassFixture<InventoryApiFactory>
{
    private const string FrontEnd = "https://frontend.test";

    [Fact]
    public async Task Reports_healthy_without_asking_the_upstream()
    {
        var client = factory.CreateClientWithSource(() => throw new InvalidOperationException("the upstream must not be called"));

        var response = await client.GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Reports_ready_once_a_verified_dataset_is_available()
    {
        var client = factory.CreateClientWithSource(() => Task.FromResult<Inventory.Core.Results.Result<Inventory.Core.InventorySnapshot>>(
            new Inventory.Core.InventorySnapshot([], DateTimeOffset.UnixEpoch)));

        var response = await client.GetAsync("/healthz/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Reports_not_ready_when_the_dataset_cannot_be_verified()
    {
        var client = factory.CreateClientWithSource(() => Task.FromResult<Inventory.Core.Results.Result<Inventory.Core.InventorySnapshot>>(
            new Inventory.Core.Results.InventoryFailure(Inventory.Core.Results.InventoryFailureKind.InvalidData, "secret-ish detail")));

        var response = await client.GetAsync("/healthz/ready");
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("Unhealthy", body);
    }

    [Fact]
    public async Task Lets_the_front_end_send_trace_context_headers()
    {
        var client = ClientAllowing(FrontEnd);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/inventory/categories");
        preflight.Headers.Add("Origin", FrontEnd);
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "traceparent");

        var response = await client.SendAsync(preflight);

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Headers", out var headers));
        Assert.Contains("traceparent", string.Join(",", headers), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Does_not_let_the_front_end_send_any_other_header()
    {
        var client = ClientAllowing(FrontEnd);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/inventory/categories");
        preflight.Headers.Add("Origin", FrontEnd);
        preflight.Headers.Add("Access-Control-Request-Method", "GET");
        preflight.Headers.Add("Access-Control-Request-Headers", "x-custom");

        var response = await client.SendAsync(preflight);

        var allowed = response.Headers.TryGetValues("Access-Control-Allow-Headers", out var headers) ? string.Join(",", headers) : "";
        Assert.DoesNotContain("x-custom", allowed, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Starts_without_application_insights_when_no_connection_string_is_configured()
    {
        var client = factory.WithWebHostBuilder(builder => builder.UseSetting("APPLICATIONINSIGHTS_CONNECTION_STRING", "")).CreateClient();

        var response = await client.GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Lets_a_configured_front_end_origin_read_responses()
    {
        var client = ClientAllowing(FrontEnd);

        var response = await client.SendAsync(Get("/healthz", origin: FrontEnd));

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowed));
        Assert.Equal(FrontEnd, Assert.Single(allowed));
    }

    [Fact]
    public async Task Does_not_let_any_other_origin_read_responses()
    {
        var client = ClientAllowing(FrontEnd);

        var response = await client.SendAsync(Get("/healthz", origin: "https://elsewhere.test"));

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Allows_no_origin_at_all_when_none_is_configured()
    {
        var response = await factory.CreateClient().SendAsync(Get("/healthz", origin: FrontEnd));

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Allows_the_front_end_only_to_read_not_to_change_anything()
    {
        var client = ClientAllowing(FrontEnd);
        using var preflight = new HttpRequestMessage(HttpMethod.Options, "/api/inventory/categories");
        preflight.Headers.Add("Origin", FrontEnd);
        preflight.Headers.Add("Access-Control-Request-Method", "DELETE");

        var response = await client.SendAsync(preflight);

        // The middleware answers a preflight with the methods it does allow; the browser then refuses DELETE.
        var allowed = response.Headers.TryGetValues("Access-Control-Allow-Methods", out var methods) ? string.Join(",", methods) : "";
        Assert.DoesNotContain("DELETE", allowed, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("GET", allowed);
    }

    private HttpClient ClientAllowing(string origin) =>
        factory.WithWebHostBuilder(builder => builder.UseSetting("Cors:AllowedOrigins:0", origin)).CreateClient();

    private static HttpRequestMessage Get(string path, string origin)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Add("Origin", origin);
        return request;
    }
}

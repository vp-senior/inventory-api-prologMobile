using System.Net;
using Inventory.Core;
using Inventory.Core.Results;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;

namespace Inventory.Api.Tests;

public class LoggingTests(InventoryApiFactory factory) : IClassFixture<InventoryApiFactory>
{
    [Fact]
    public async Task Logs_a_warning_with_the_failure_kind_and_status_when_a_request_fails()
    {
        var logs = new CapturingLoggerProvider();
        var client = factory
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)))
            .CreateClientWithSource(() => Task.FromResult<Result<InventorySnapshot>>(
                new InventoryFailure(InventoryFailureKind.Unavailable, "Upstream is down.")));

        var response = await client.GetAsync("/api/inventory/categories");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var entry = Assert.Single(logs.Entries, e => e.EventId.Id == 1002);
        Assert.Equal(LogLevel.Warning, entry.Level);
        Assert.Equal(InventoryFailureKind.Unavailable, entry.Fields["FailureKind"]);
        Assert.Equal(503, entry.Fields["StatusCode"]);
        Assert.Equal("/api/inventory/categories", entry.Fields["Path"]);
    }

    [Fact]
    public async Task Logs_which_category_was_served_and_from_how_many_records()
    {
        var logs = new CapturingLoggerProvider();
        var client = factory
            .WithWebHostBuilder(builder => builder.ConfigureLogging(logging => logging.AddProvider(logs)))
            .CreateClientWithSource(() => Task.FromResult<Result<InventorySnapshot>>(new InventorySnapshot(
                [new InventoryRecord(1, "Printer", "Electronics", 10m, 1, DateTimeOffset.UnixEpoch)],
                DateTimeOffset.UnixEpoch)));

        await client.GetAsync("/api/inventory/categories?category=electronics");

        var entry = Assert.Single(logs.Entries, e => e.EventId.Id == 1001);
        Assert.Equal("electronics", entry.Fields["Category"]);
        Assert.Equal(1, entry.Fields["TotalRecords"]);
    }

    [Fact]
    public async Task Logs_its_version_and_slot_when_it_starts()
    {
        var logs = new CapturingLoggerProvider();
        var client = factory
            .WithWebHostBuilder(builder => builder
                .UseSetting("Deployment:Slot", "staging")
                .ConfigureLogging(logging => logging.AddProvider(logs)))
            .CreateClient();

        await client.GetAsync("/healthz");

        var entry = Assert.Single(logs.Entries, e => e.EventId.Id == 1000);
        Assert.Equal("staging", entry.Fields["Slot"]);
        Assert.False(string.IsNullOrWhiteSpace(entry.Fields["Version"] as string));
    }
}

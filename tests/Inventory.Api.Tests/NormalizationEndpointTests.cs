using System.Net;
using System.Text.Json;
using Inventory.Core;
using Inventory.Core.Results;

namespace Inventory.Api.Tests;

public class NormalizationEndpointTests(InventoryApiFactory factory) : IClassFixture<InventoryApiFactory>
{
    private const string Endpoint = "/api/inventory/normalization";

    private static readonly DateTimeOffset RetrievedAt = new(2026, 11, 23, 9, 30, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset Updated = new(2026, 10, 15, 12, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Returns_each_canonical_category_with_the_raw_spellings_that_map_to_it()
    {
        var client = factory.CreateClientWithSource(() => Success(
            new InventoryRecord(1001, "Printer", " electronics ", 10m, 2, Updated),
            new InventoryRecord(1002, "Scanner", "ELECTRONICS", 10m, 1, Updated),
            new InventoryRecord(1003, "Monitor", "ELECTRONICS", 10m, 1, Updated),
            new InventoryRecord(1004, "Old Stock", "Discontinued", 5m, 0, Updated)));

        var response = await client.GetAsync(Endpoint);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var expected = JsonDocument.Parse(
            """
            {
              "retrievedAt": "2026-11-23T09:30:00Z",
              "totalRecords": 4,
              "rawSpellingCount": 3,
              "canonicalCategoryCount": 2,
              "categories": [
                { "category": "Discontinued", "recordCount": 1, "spellings": [ { "spelling": "Discontinued", "recordCount": 1 } ] },
                {
                  "category": "Electronics",
                  "recordCount": 3,
                  "spellings": [
                    { "spelling": " electronics ", "recordCount": 1 },
                    { "spelling": "ELECTRONICS", "recordCount": 2 }
                  ]
                }
              ]
            }
            """);
        var actualText = await response.Content.ReadAsStringAsync();
        using var actual = JsonDocument.Parse(actualText);
        Assert.True(JsonElement.DeepEquals(expected.RootElement, actual.RootElement), actualText);
    }

    [Fact]
    public async Task Answers_an_upstream_failure_with_a_problem_response()
    {
        var client = factory.CreateClientWithSource(() =>
            Task.FromResult<Result<InventorySnapshot>>(new InventoryFailure(InventoryFailureKind.Timeout, "Too slow.")));

        var response = await client.GetAsync(Endpoint);

        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    private static Task<Result<InventorySnapshot>> Success(params InventoryRecord[] records) =>
        Task.FromResult<Result<InventorySnapshot>>(new InventorySnapshot(records, RetrievedAt));
}

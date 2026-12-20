using Inventory.Core.Aggregation;
using Inventory.Core.Results;

namespace Inventory.Core.Tests;

public class InventoryReportServiceTests
{
    [Fact]
    public async Task Aggregates_the_snapshot_and_keeps_its_retrieval_time()
    {
        var retrievedAt = new DateTimeOffset(2026, 11, 23, 9, 30, 0, TimeSpan.Zero);
        var source = new StubSource(new InventorySnapshot(
            [Records.Create(1, quantity: 2, price: 3m), Records.Create(2, quantity: 0)],
            retrievedAt));
        var service = new InventoryReportService(source, new InventoryAggregator());

        var result = await service.GetReportAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(retrievedAt, result.Value.RetrievedAt);
        Assert.Equal(2, result.Value.Aggregation.TotalRecordCount);
        Assert.Equal(6m, Assert.Single(result.Value.Aggregation.Categories).TotalInventoryValue);
    }

    [Fact]
    public async Task Passes_a_source_failure_through_untouched()
    {
        var failure = new InventoryFailure(InventoryFailureKind.Unavailable, "down") { RetryAfter = TimeSpan.FromSeconds(9) };
        var service = new InventoryReportService(new StubSource(failure), new InventoryAggregator());

        var result = await service.GetReportAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Same(failure, result.Failure);
    }

    [Theory]
    [InlineData("Electronics")]
    [InlineData("electronics")]
    [InlineData("  ELECTRONICS ")]
    public async Task Returns_only_the_requested_category_matched_without_regard_to_case_or_spacing(string category)
    {
        var service = ServiceOver(
            Records.Create(1, category: " electronics", quantity: 2, price: 5m),
            Records.Create(2, category: "Toys", quantity: 1),
            Records.Create(3, category: "ELECTRONICS", quantity: 1, price: 1m));

        var result = await service.GetReportAsync(category, CancellationToken.None);

        Assert.True(result.IsSuccess);
        var only = Assert.Single(result.Value.Aggregation.Categories);
        Assert.Equal("Electronics", only.Category);
        Assert.Equal([1, 3], only.Items.Select(item => item.Id));
        Assert.Equal(11m, only.TotalInventoryValue);
    }

    [Fact]
    public async Task Counts_only_the_records_of_the_requested_category_so_the_summary_still_reconciles()
    {
        var service = ServiceOver(
            Records.Create(1, category: "Electronics", quantity: 2),
            Records.Create(2, category: "Electronics", quantity: 0),
            Records.Create(3, category: "Toys", quantity: 1),
            Records.Create(4, category: "Toys", quantity: 0));

        var result = await service.GetReportAsync("electronics", CancellationToken.None);

        Assert.True(result.IsSuccess);
        var aggregation = result.Value.Aggregation;
        Assert.Equal(2, aggregation.TotalRecordCount);
        Assert.Equal(1, aggregation.ExcludedRecordCount);
        Assert.Equal(1, aggregation.AvailableRecordCount);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Returns_every_category_when_no_category_is_requested(string? category)
    {
        var service = ServiceOver(
            Records.Create(1, category: "Electronics"),
            Records.Create(2, category: "Toys"));

        var result = await service.GetReportAsync(category, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(["Electronics", "Toys"], result.Value.Aggregation.Categories.Select(c => c.Category));
        Assert.Equal(2, result.Value.Aggregation.TotalRecordCount);
    }

    [Theory]
    [InlineData("Garden")]
    [InlineData("Discontinued")]
    public async Task Returns_no_categories_rather_than_a_failure_when_the_requested_one_has_no_stock(string category)
    {
        var service = ServiceOver(
            Records.Create(1, category: "Electronics"),
            Records.Create(2, category: "Discontinued", quantity: 0));

        var result = await service.GetReportAsync(category, CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value.Aggregation.Categories);
    }

    [Fact]
    public async Task Passes_a_source_failure_through_untouched_when_a_category_is_requested()
    {
        var failure = new InventoryFailure(InventoryFailureKind.Timeout, "slow");
        var service = new InventoryReportService(new StubSource(failure), new InventoryAggregator());

        var result = await service.GetReportAsync("Electronics", CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Same(failure, result.Failure);
    }

    private static InventoryReportService ServiceOver(params InventoryRecord[] records) =>
        new(new StubSource(new InventorySnapshot(records, Records.BaseTime)), new InventoryAggregator());

    private sealed class StubSource(Result<InventorySnapshot> result) : IInventoryRecordSource
    {
        public Task<Result<InventorySnapshot>> GetSnapshotAsync(CancellationToken cancellationToken) =>
            Task.FromResult(result);
    }
}

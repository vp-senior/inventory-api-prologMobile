using Inventory.Core.Aggregation;
using Inventory.Core.Results;

namespace Inventory.Core.Tests;

public class CategoryNormalizationServiceTests
{
    [Fact]
    public async Task Describes_the_snapshot_and_keeps_its_retrieval_time()
    {
        var retrievedAt = new DateTimeOffset(2026, 11, 23, 9, 30, 0, TimeSpan.Zero);
        var service = new CategoryNormalizationService(
            new FixedSource(new InventorySnapshot([Records.Create(1, category: " toys"), Records.Create(2, category: "Toys")], retrievedAt)),
            new CategoryNormalizer());

        var result = await service.GetNormalizationAsync(CancellationToken.None);

        Assert.True(result.IsSuccess);
        Assert.Equal(retrievedAt, result.Value.RetrievedAt);
        var category = Assert.Single(result.Value.Normalization.Categories);
        Assert.Equal("Toys", category.Category);
        Assert.Equal(2, category.Spellings.Count);
    }

    [Fact]
    public async Task Passes_a_source_failure_through_untouched()
    {
        var failure = new InventoryFailure(InventoryFailureKind.InvalidData, "incomplete") { Details = ["page 3 is short"] };
        var service = new CategoryNormalizationService(new FixedSource(failure), new CategoryNormalizer());

        var result = await service.GetNormalizationAsync(CancellationToken.None);

        Assert.False(result.IsSuccess);
        Assert.Same(failure, result.Failure);
    }

    private sealed class FixedSource(Result<InventorySnapshot> result) : IInventoryRecordSource
    {
        public Task<Result<InventorySnapshot>> GetSnapshotAsync(CancellationToken cancellationToken) => Task.FromResult(result);
    }
}

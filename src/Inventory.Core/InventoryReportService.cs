using Inventory.Core.Aggregation;
using Inventory.Core.Results;

namespace Inventory.Core;

/// <summary>
/// The single use case of this application: obtain the complete dataset, then aggregate it.
/// </summary>
public sealed class InventoryReportService(IInventoryRecordSource source, InventoryAggregator aggregator)
{
    /// <summary>Aggregates the whole dataset.</summary>
    public Task<Result<InventoryReport>> GetReportAsync(CancellationToken cancellationToken) =>
        GetReportAsync(category: null, cancellationToken);

    /// <summary>
    /// Aggregates the records of one category, or the whole dataset when <paramref name="category"/>
    /// is null or blank. The category is matched the way records are grouped (see
    /// <see cref="CategoryName"/>), so "electronics" and " ELECTRONICS " both select Electronics.
    /// </summary>
    /// <remarks>
    /// The filter is applied before aggregation, so the report's counts describe the selected
    /// category alone and still reconcile: available + excluded = total.
    /// </remarks>
    public async Task<Result<InventoryReport>> GetReportAsync(string? category, CancellationToken cancellationToken)
    {
        var snapshot = await source.GetSnapshotAsync(cancellationToken);
        if (!snapshot.IsSuccess)
        {
            return snapshot.Failure;
        }

        IReadOnlyCollection<InventoryRecord> records = snapshot.Value.Records;
        if (!string.IsNullOrWhiteSpace(category))
        {
            var wanted = CategoryName.Normalize(category);
            records = records
                .Where(record => string.Equals(CategoryName.Normalize(record.Category), wanted, StringComparison.Ordinal))
                .ToList();
        }

        var aggregation = aggregator.Aggregate(records);
        return new InventoryReport(aggregation, snapshot.Value.RetrievedAt);
    }
}

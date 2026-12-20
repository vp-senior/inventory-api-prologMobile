using Inventory.Core.Aggregation;
using Inventory.Core.Results;

namespace Inventory.Core;

/// <summary>
/// Obtains the complete, verified dataset and describes how its category spellings were normalised.
/// It reads the same snapshot as <see cref="InventoryReportService"/>, so the two always agree.
/// </summary>
public sealed class CategoryNormalizationService(IInventoryRecordSource source, CategoryNormalizer normalizer)
{
    public async Task<Result<CategoryNormalizationReport>> GetNormalizationAsync(CancellationToken cancellationToken)
    {
        var snapshot = await source.GetSnapshotAsync(cancellationToken);
        if (!snapshot.IsSuccess)
        {
            return snapshot.Failure;
        }

        return new CategoryNormalizationReport(normalizer.Describe(snapshot.Value.Records), snapshot.Value.RetrievedAt);
    }
}

namespace Inventory.Core.Aggregation;

/// <summary>
/// Describes which raw category spellings normalise to which canonical name. A pure function, like
/// <see cref="InventoryAggregator"/>: same input, same output, same order.
/// </summary>
public sealed class CategoryNormalizer
{
    /// <remarks>
    /// Every record counts, including those without stock: normalisation happens before the stock
    /// rule, so a category the report omits (for example one that is entirely out of stock) still
    /// appears here.
    /// </remarks>
    public CategoryNormalization Describe(IReadOnlyCollection<InventoryRecord> records)
    {
        ArgumentNullException.ThrowIfNull(records);

        var categories = records
            .GroupBy(record => CategoryName.Normalize(record.Category), StringComparer.Ordinal)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new CanonicalCategory(
                group.Key,
                group.Count(),
                group
                    .GroupBy(record => record.Category, StringComparer.Ordinal)
                    .OrderBy(spelling => spelling.Key, StringComparer.Ordinal)
                    .Select(spelling => new RawCategorySpelling(spelling.Key, spelling.Count()))
                    .ToList()))
            .ToList();

        return new CategoryNormalization(categories, records.Count);
    }
}

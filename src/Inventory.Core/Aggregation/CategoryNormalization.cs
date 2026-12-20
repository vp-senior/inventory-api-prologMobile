namespace Inventory.Core.Aggregation;

/// <summary>
/// How the category spellings found in the source data map onto canonical category names: the
/// evidence behind the grouping that <see cref="InventoryAggregator"/> does with <see cref="CategoryName"/>.
/// </summary>
/// <param name="Categories">One entry per canonical category, ordered by name.</param>
/// <param name="TotalRecordCount">How many records were examined, including those without stock.</param>
public sealed record CategoryNormalization(IReadOnlyList<CanonicalCategory> Categories, int TotalRecordCount)
{
    /// <summary>How many distinct raw spellings the source used, across every category.</summary>
    public int RawSpellingCount => Categories.Sum(category => category.Spellings.Count);
}

/// <param name="Category">The canonical name, as it appears in the aggregated report.</param>
/// <param name="RecordCount">Records that normalise to this name, with or without stock.</param>
/// <param name="Spellings">Every distinct raw spelling that normalises to this name, in ordinal order.</param>
public sealed record CanonicalCategory(string Category, int RecordCount, IReadOnlyList<RawCategorySpelling> Spellings);

/// <param name="Spelling">The category exactly as the source sent it, spaces and case included.</param>
/// <param name="RecordCount">Records that used this exact spelling.</param>
public sealed record RawCategorySpelling(string Spelling, int RecordCount);

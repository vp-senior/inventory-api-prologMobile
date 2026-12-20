using Inventory.Core;
using Inventory.Core.Aggregation;

namespace Inventory.Api.Contracts;

/// <summary>The response of GET /api/inventory/normalization.</summary>
/// <param name="RetrievedAt">When the underlying data was read from the Inventory API (UTC).</param>
/// <param name="TotalRecords">Records examined, including those without stock.</param>
/// <param name="RawSpellingCount">Distinct category spellings found in the source.</param>
/// <param name="CanonicalCategoryCount">Canonical categories those spellings normalise to.</param>
/// <param name="Categories">Each canonical category with the spellings that map to it.</param>
public sealed record CategoryNormalizationResponse(
    DateTime RetrievedAt,
    int TotalRecords,
    int RawSpellingCount,
    int CanonicalCategoryCount,
    IReadOnlyList<CanonicalCategoryResponse> Categories)
{
    public static CategoryNormalizationResponse From(CategoryNormalizationReport report)
    {
        var normalization = report.Normalization;

        return new CategoryNormalizationResponse(
            report.RetrievedAt.UtcDateTime,
            normalization.TotalRecordCount,
            normalization.RawSpellingCount,
            normalization.Categories.Count,
            normalization.Categories.Select(CanonicalCategoryResponse.From).ToList());
    }
}

public sealed record CanonicalCategoryResponse(string Category, int RecordCount, IReadOnlyList<RawSpellingResponse> Spellings)
{
    public static CanonicalCategoryResponse From(CanonicalCategory category) =>
        new(
            category.Category,
            category.RecordCount,
            category.Spellings.Select(spelling => new RawSpellingResponse(spelling.Spelling, spelling.RecordCount)).ToList());
}

public sealed record RawSpellingResponse(string Spelling, int RecordCount);

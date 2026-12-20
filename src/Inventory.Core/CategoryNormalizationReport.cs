using Inventory.Core.Aggregation;

namespace Inventory.Core;

/// <summary>How the source's category spellings map to canonical names, and when the data was retrieved.</summary>
public sealed record CategoryNormalizationReport(CategoryNormalization Normalization, DateTimeOffset RetrievedAt);

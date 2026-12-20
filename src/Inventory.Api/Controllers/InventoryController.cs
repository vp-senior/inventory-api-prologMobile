using Inventory.Api.Contracts;
using Inventory.Api.Diagnostics;
using Inventory.Core;
using Microsoft.AspNetCore.Mvc;

namespace Inventory.Api.Controllers;

[ApiController]
[Route("api/inventory")]
public sealed class InventoryController(
    InventoryReportService reports,
    CategoryNormalizationService normalization,
    ILogger<InventoryController> logger) : ControllerBase
{
    /// <summary>
    /// Inventory aggregated by category: total value, available record count, most recently
    /// updated record, and the records those figures were computed from.
    /// </summary>
    /// <param name="category">
    /// Optional. Only this category, matched without regard to case or spacing
    /// (<c>?category=electronics</c>). Omitted or blank means every category. A category with no
    /// stock, or one that does not exist, gives an empty list rather than an error.
    /// </param>
    /// <param name="cancellationToken">Cancelled when the caller disconnects.</param>
    [HttpGet("categories")]
    [ProducesResponseType<InventoryCategoriesResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<IActionResult> GetCategories([FromQuery] string? category, CancellationToken cancellationToken)
    {
        var report = await reports.GetReportAsync(category, cancellationToken);
        if (!report.IsSuccess)
        {
            return this.ToProblem(report.Failure, logger);
        }

        var aggregation = report.Value.Aggregation;
        Log.ReportServed(
            logger,
            string.IsNullOrWhiteSpace(category) ? "all categories" : category.Trim(),
            aggregation.Categories.Count,
            aggregation.TotalRecordCount,
            report.Value.RetrievedAt);
        return Ok(InventoryCategoriesResponse.From(report.Value));
    }

    /// <summary>
    /// How the raw category spellings in the source map to the canonical categories of the report,
    /// with a record count for each spelling. Records without stock are included, so a category the
    /// report omits for having no stock still appears here.
    /// </summary>
    [HttpGet("normalization")]
    [ProducesResponseType<CategoryNormalizationResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status502BadGateway, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable, "application/problem+json")]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status504GatewayTimeout, "application/problem+json")]
    public async Task<IActionResult> GetNormalization(CancellationToken cancellationToken)
    {
        var report = await normalization.GetNormalizationAsync(cancellationToken);

        return report.IsSuccess
            ? Ok(CategoryNormalizationResponse.From(report.Value))
            : this.ToProblem(report.Failure, logger);
    }
}

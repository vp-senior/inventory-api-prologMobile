using Inventory.Core.Results;

namespace Inventory.Api.Diagnostics;

/// <summary>
/// The host's log messages. Source-generated, so they cost nothing when the level is off, and every
/// placeholder becomes a structured field (customDimensions in Application Insights).
/// </summary>
internal static partial class Log
{
    [LoggerMessage(
        EventId = 1000,
        Level = LogLevel.Information,
        Message = "Inventory API {Version} (commit {Commit}) started in slot {Slot}, environment {Environment}")]
    public static partial void Started(ILogger logger, string version, string? commit, string slot, string environment);

    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Information,
        Message = "Inventory report served for {Category}: {CategoryCount} categories from {TotalRecords} records, snapshot retrieved {RetrievedAt}")]
    public static partial void ReportServed(ILogger logger, string category, int categoryCount, int totalRecords, DateTimeOffset retrievedAt);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Warning,
        Message = "Request for {Path} answered {StatusCode}: {FailureKind}: {FailureMessage}")]
    public static partial void RequestFailed(ILogger logger, string path, int statusCode, InventoryFailureKind failureKind, string failureMessage);
}

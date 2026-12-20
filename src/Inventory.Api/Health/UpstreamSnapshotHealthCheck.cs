using Inventory.Core;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Inventory.Api.Health;

/// <summary>
/// Readiness: healthy only when a complete, verified dataset is available, which means it reads the
/// upstream if the cache is empty. App Service calls it while warming a slot up before a swap
/// (WEBSITE_SWAP_WARMUP_PING_PATH), so the first request after a release is served from the cache.
/// Not used for liveness: an upstream outage is not a reason to restart this app.
/// </summary>
internal sealed class UpstreamSnapshotHealthCheck(IInventoryRecordSource source) : IHealthCheck
{
    public const string Name = "upstream-snapshot";
    public const string ReadyTag = "ready";

    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        var snapshot = await source.GetSnapshotAsync(cancellationToken);

        return snapshot.IsSuccess
            ? HealthCheckResult.Healthy($"A verified dataset of {snapshot.Value.Records.Count} records is available.")
            : HealthCheckResult.Unhealthy($"{snapshot.Failure.Kind}: {snapshot.Failure.Message}");
    }
}

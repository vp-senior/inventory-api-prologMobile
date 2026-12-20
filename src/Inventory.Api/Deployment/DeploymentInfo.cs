using System.Reflection;

namespace Inventory.Api.Deployment;

/// <summary>
/// Which build is running, and where. The version and commit travel with the code when App Service
/// swaps slots; the slot name is a slot-sticky setting (<c>Deployment__Slot</c>) and stays behind.
/// So after a swap, production reports the version that staging reported before it.
/// </summary>
/// <param name="Slot">The App Service slot ("production", "staging"), or "local" when not configured.</param>
/// <param name="Version">The build's version, without the commit suffix.</param>
/// <param name="Commit">The git commit the build came from, when the SDK recorded one.</param>
/// <param name="Environment">The ASP.NET Core environment name.</param>
public sealed record DeploymentInfo(string Slot, string Version, string? Commit, string Environment)
{
    public const string SlotSettingName = "Deployment:Slot";

    public static DeploymentInfo From(IConfiguration configuration, IHostEnvironment environment, Assembly assembly)
    {
        var slot = configuration[SlotSettingName];
        var (version, commit) = ParseInformationalVersion(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);

        return new DeploymentInfo(
            string.IsNullOrWhiteSpace(slot) ? "local" : slot.Trim(),
            version,
            commit,
            environment.EnvironmentName);
    }

    /// <summary>The SDK writes "1.2.0+&lt;commit sha&gt;" when it knows the commit, plain "1.2.0" otherwise.</summary>
    internal static (string Version, string? Commit) ParseInformationalVersion(string? informationalVersion)
    {
        if (string.IsNullOrWhiteSpace(informationalVersion))
        {
            return ("unknown", null);
        }

        var plus = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        return plus < 0
            ? (informationalVersion, null)
            : (informationalVersion[..plus], informationalVersion[(plus + 1)..]);
    }
}

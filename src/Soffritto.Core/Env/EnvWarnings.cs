using Soffritto.Core.Configuration;
using Soffritto.Core.Docker;

namespace Soffritto.Core.Env;

/// <summary>The warnings about an environment's env files, the same for the app and the MCP: names only, never values.</summary>
public static class EnvWarnings
{
    /// <summary>
    /// Docker: every warning of <see cref="EnvResolver"/>, a {poolUrl} variable without a pool port included,
    /// because the slot's env is written from the configuration and the variable stays empty.
    /// Local: the lines <see cref="EnvPoolSync"/> cannot write (unresolvable value, missing env file); a
    /// {poolUrl} variable only while the environment holds pool ports, since with the tunnel off the clone
    /// is meant to be reached on this machine only.
    /// </summary>
    public static async Task<IReadOnlyList<string>> ReadAsync(AppConfiguration c, int number, CancellationToken ct = default)
    {
        if (c.Environment(number) is not { } environment)
        {
            return [];
        }

        var poolUrls = await DockerEnvironmentProvisioner.PoolUrlsAsync(number, ct).ConfigureAwait(false);
        if (environment.Kind == EnvironmentKind.Docker)
        {
            var slot = DockerSlot.Of(c, environment);
            var warnings = new List<string>();
            if (await PrivateFiles.AdoptAsync(c, ct: ct).ConfigureAwait(false) is { } adoptError)
            {
                warnings.Add(adoptError);
            }

            foreach (var entry in slot.Repositories)
            {
                warnings.AddRange((await EnvResolver.ResolveAsync(c, entry, slot, poolUrls, targetIsNew: false, ct: ct).ConfigureAwait(false)).Warnings);
            }

            return warnings.Distinct(StringComparer.Ordinal).ToList();
        }

        var tunnelOn = TunnelPool.Read().Any(a => a.Environment == number);
        var plan = await EnvPoolSync.PlanAsync(c, number, EnvSyncScope.All, ct: ct, poolUrls: poolUrls).ConfigureAwait(false);
        return plan
            .Where(change => change.Outcome == EnvPoolSync.NoTarget
                || (change.Outcome == EnvPoolSync.Unresolvable && (tunnelOn || change.Missing?.StartsWith("{poolUrl", StringComparison.Ordinal) != true)))
            .Select(change => change.Detail ?? $"{change.Name} of {change.Repository}: {change.Outcome}")
            .Distinct(StringComparer.Ordinal)
            .ToList();
    }
}

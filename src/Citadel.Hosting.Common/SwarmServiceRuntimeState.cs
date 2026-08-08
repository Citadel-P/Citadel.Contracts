using System.Security.Cryptography;
using System.Text;

namespace Hosting.Common;

public sealed record SwarmServiceRuntimeState(
    string Image,
    string SchedulingMode,
    long? Replicas,
    IReadOnlyList<string> Command,
    IReadOnlyList<string> Arguments,
    IReadOnlyList<string> Environment,
    string? User,
    string? WorkingDirectory,
    IReadOnlyList<string> HealthCheckTest,
    long? HealthCheckInterval,
    long? HealthCheckTimeout,
    int? HealthCheckRetries,
    long? HealthCheckStartPeriod,
    long? StopGracePeriod,
    IReadOnlyList<string> Ports,
    IReadOnlyList<string> NetworkIds,
    IReadOnlyList<string> Mounts,
    IReadOnlyList<string> Secrets,
    IReadOnlyList<string> Configs,
    long? LimitNanoCpus,
    long? LimitMemoryBytes,
    long? ReservationNanoCpus,
    long? ReservationMemoryBytes,
    IReadOnlyList<string> PlacementConstraints,
    string? RestartCondition,
    long? RestartDelay,
    long? RestartMaximumAttempts,
    long? RestartWindow,
    long? UpdateParallelism,
    long? UpdateDelay,
    string? UpdateOrder,
    string? UpdateFailureAction,
    IReadOnlyDictionary<string, string>? Labels = null);

public static class SwarmServiceRuntimeStateHasher
{
    private const long DockerDefaultStopGracePeriod = 10_000_000_000;
    private const long DockerDefaultRestartDelay = 5_000_000_000;

    public static string Hash(SwarmServiceRuntimeState state)
    {
        var value = new StringBuilder(1024);
        Append(value, state.Image);
        Append(value, NormalizeSchedulingMode(state.SchedulingMode));
        Append(value, state.Replicas);
        AppendSequence(value, state.Command, preserveOrder: true);
        AppendSequence(value, state.Arguments, preserveOrder: true);
        AppendSequence(value, state.Environment, preserveOrder: false);
        Append(value, EmptyToNull(state.User));
        Append(value, EmptyToNull(state.WorkingDirectory));
        AppendSequence(value, state.HealthCheckTest, preserveOrder: true);
        Append(value, state.HealthCheckInterval);
        Append(value, state.HealthCheckTimeout);
        Append(value, state.HealthCheckRetries);
        Append(value, state.HealthCheckStartPeriod);
        Append(value, DefaultToNull(state.StopGracePeriod, DockerDefaultStopGracePeriod));
        AppendSequence(value, state.Ports, preserveOrder: false);
        AppendSequence(value, state.NetworkIds, preserveOrder: false);
        AppendSequence(value, state.Mounts, preserveOrder: false);
        AppendSequence(value, state.Secrets, preserveOrder: false);
        AppendSequence(value, state.Configs, preserveOrder: false);
        Append(value, state.LimitNanoCpus);
        Append(value, state.LimitMemoryBytes);
        Append(value, state.ReservationNanoCpus);
        Append(value, state.ReservationMemoryBytes);
        AppendSequence(value, state.PlacementConstraints, preserveOrder: false);
        Append(value, NormalizeRestartCondition(state.RestartCondition));
        Append(value, DefaultToNull(state.RestartDelay, DockerDefaultRestartDelay));
        Append(value, ZeroToNull(state.RestartMaximumAttempts));
        Append(value, ZeroToNull(state.RestartWindow));
        Append(value, state.UpdateParallelism);
        Append(value, state.UpdateDelay);
        Append(value, Normalize(state.UpdateOrder));
        Append(value, Normalize(state.UpdateFailureAction));
        AppendLabels(value, state.Labels);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value.ToString())));
    }

    private static void AppendLabels(StringBuilder builder, IReadOnlyDictionary<string, string>? labels)
    {
        if (labels is not { Count: > 0 })
            return;

        foreach (var (key, value) in labels.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            Append(builder, key);
            Append(builder, value);
        }
        builder.Append('|');
    }

    private static void AppendSequence(StringBuilder builder, IEnumerable<string> values, bool preserveOrder)
    {
        var normalized = preserveOrder ? values : values.Order(StringComparer.Ordinal);
        foreach (var value in normalized)
            Append(builder, value);
        builder.Append('|');
    }

    private static void Append<T>(StringBuilder builder, T value)
    {
        var text = value?.ToString() ?? string.Empty;
        builder.Append(text.Length).Append(':').Append(text).Append(';');
    }

    private static string? EmptyToNull(string? value) => string.IsNullOrEmpty(value) ? null : value;
    private static string? Normalize(string? value) => EmptyToNull(value)?.ToLowerInvariant();
    private static string? NormalizeSchedulingMode(string? value) => Normalize(value) switch
    {
        "replicated" => "Replicated",
        "global" => "Global",
        _ => EmptyToNull(value)
    };
    private static string? NormalizeRestartCondition(string? value)
    {
        var normalized = Normalize(value);
        return normalized == "any" ? null : normalized;
    }
    private static long? DefaultToNull(long? value, long defaultValue) => value == defaultValue ? null : value;
    private static long? ZeroToNull(long? value) => value == 0 ? null : value;
}

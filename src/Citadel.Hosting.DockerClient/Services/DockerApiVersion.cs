namespace Hosting.DockerClient.Services;

internal static class DockerApiVersion
{
    internal const string MinimumSupported = "1.41";
    internal const string MaximumSupported = "1.49";

    internal static bool TryNegotiate(
        string? daemonMaximum,
        string? daemonMinimum,
        out string negotiated)
    {
        negotiated = string.Empty;
        if (!System.Version.TryParse(daemonMaximum, out var daemonVersion)
            || !System.Version.TryParse(MinimumSupported, out var minimum)
            || !System.Version.TryParse(MaximumSupported, out var maximum)
            || daemonVersion < minimum)
        {
            return false;
        }

        System.Version? daemonMinimumVersion = null;
        if (!string.IsNullOrWhiteSpace(daemonMinimum)
            && !System.Version.TryParse(daemonMinimum, out daemonMinimumVersion))
        {
            return false;
        }

        if (daemonMinimumVersion is not null && daemonMinimumVersion > maximum)
        {
            return false;
        }

        var selected = daemonVersion < maximum ? daemonVersion : maximum;
        if (daemonMinimumVersion is not null && selected < daemonMinimumVersion)
        {
            return false;
        }

        negotiated = selected.ToString(2);
        return true;
    }

    internal static bool TryNegotiate(string? daemonMaximum, out string negotiated)
        => TryNegotiate(daemonMaximum, daemonMinimum: null, out negotiated);
}

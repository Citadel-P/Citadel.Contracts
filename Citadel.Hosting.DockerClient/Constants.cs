using System.Reflection;

namespace Hosting.DockerClient;

public static class Constants
{
    public static string GetAssemblyVersion
    {
        get
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version;
            return $"{version?.Major}.{version?.Minor}.{version?.Build}";
        }
    }

    public const string HeaderVersionKey = "agent-version";
}
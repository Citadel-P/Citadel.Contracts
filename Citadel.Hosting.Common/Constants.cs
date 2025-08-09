using System.Reflection;

namespace Hosting.Common;

public static class Constants
{
    public static class WellKnownSignalRGroups
    {
        public static string PlatformsGroup => "platforms";
        public static string DockerDaemonGroup(Guid platformId) => $"docker-daemon:{platformId}";
        public static string ContainerInfoGroup(string containerId) => $"container-info:{containerId}";
        public static string ContainerLogGroup(string containerId) => $"container-log:{containerId}";
        public static string ContainersGroup(Guid platformId) => $"containers:{platformId}";
    }
    
    public const string LocalDockerHostUrl = "http://localhost.docker";
    public const string JwtFilePath = "./data/jwtsecret";
    public const string DbFilePath = "./data/citadel.db";
    public const string LogPath = "./data/logs";
    public const string DefaultImagesDefinitionsPath = "./data/default.docker.images.json";
    public const string AccessToken = "access_token";
    public const string RefreshToken = "refresh_token";

    public static string GetAssemblyVersion
    {
        get
        {
            var version = Assembly.GetEntryAssembly()?.GetName().Version;
            return $"{version?.Major}.{version?.Minor}.{version?.Build}";
        }
    }

}
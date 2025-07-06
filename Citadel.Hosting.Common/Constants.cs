using System.Reflection;

namespace Hosting.Common;

public static class Constants
{
    public static class Api
    {
        public const string ProblemContentType = "application/problem+json";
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
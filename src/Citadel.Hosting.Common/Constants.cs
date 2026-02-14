using System.Reflection;

namespace Hosting.Common;

public static class Constants
{
    public static class WellKnownSignalRGroups
    {
        public static string PlatformsGroup => "platforms";
        public static string DeploymentsGroup => "deployments";
        public static string DeploymentGroup(Guid deploymentId) => $"deployment:{deploymentId}";
        public static string DockerDaemonGroup(Guid platformId) => $"docker-daemon:{platformId}";
        public static string ContainerInfoGroup(string containerId) => $"container-info:{containerId}";
        public static string ContainerLogGroup(string containerId) => $"container-log:{containerId}";
        public static string ActivityGroup(Guid resourceId) => $"activity:{resourceId}";
        public static string ContainerExecGroup(string containerId, string sessionId) => $"container-exec:{containerId}:{sessionId}";
        public static string ContainersGroup(Guid platformId) => $"containers:{platformId}";
        public static string ImagesGroup(Guid platformId) => $"images:{platformId}";
    }
    
    public const string LocalDockerHostUrl = "http://localhost.docker";
    public const string JwtFilePath = "./data/jwtsecret";

    public const string PrivateKeyFile = "./data/keys/id_ed25519";
    public const string PublicKeyFile = "./data/keys/id_ed25519.pub";
    public const string NonceHeaderKey = "x-nonce-bin";
    public const string SignatureHeaderKey = "x-signature-bin";


    public const string DbFilePath = "./data/citadel.db";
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

    public static readonly string DefaultRegistryName = "Docker Hub";
    public static readonly Guid DefaultRegistryId = Guid.Parse("00000000-0000-0000-0000-000000000100");

    public static readonly Guid SystemId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public static readonly Guid DefaultAdminId = Guid.Parse("00000000-0000-0000-0000-000000000002");

}
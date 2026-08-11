namespace Hosting.Common;

public static class Constants
{
    public const int EdgeAgentProtocolVersion = 2;

    public static class WellKnownSignalRGroups
    {
        public static string StacksGroup => "stacks";
        public static string PlatformsGroup => "platforms";
        public static string DeploymentsGroup => "deployments";
        public static string SwarmServicesGroup => "swarm-services";
        public static string SwarmServicesGroupForPlatform(Guid platformId) => $"swarm-services:{platformId}";
        public static string GitRepositoriesGroup => "git-repositories";
        public static string BackupRepositoriesGroup => "backup-repositories";
        public static string BackupPoliciesGroup => "backup-policies";
        public static string BuildProjectsGroup => "build-projects";
        public static string BuildAgentPoolsGroup => "build-agent-pools";
        public static string AutomationActionsGroup => "automation-actions";
        public static string StackGroup(Guid stackId) => $"stack:{stackId}";
        public static string StackInfoGroup(Guid stackId) => $"stack-info:{stackId}";
        public static string GitRepoGroup(Guid gitRepoId) => $"git-repo:{gitRepoId}";
        public static string DeploymentGroup(Guid deploymentId) => $"deployment:{deploymentId}";
        public static string SwarmServiceGroup(Guid serviceId) => $"swarm-service:{serviceId}";
        public static string BackupRepositoryGroup(Guid backupRepositoryId) => $"backup-repository:{backupRepositoryId}";
        public static string BackupPolicyGroup(Guid backupPolicyId) => $"backup-policy:{backupPolicyId}";
        public static string BackupRunGroup(Guid backupRunId) => $"backup-run:{backupRunId}";
        public static string BackupRunsGroup(Guid backupPolicyId) => $"backup-runs:{backupPolicyId}";
        public static string BackupRestoreRunGroup(Guid backupRestoreRunId) => $"backup-restore-run:{backupRestoreRunId}";
        public static string BackupRestoreRunsGroup(Guid backupPolicyId) => $"backup-restore-runs:{backupPolicyId}";
        public static string BuildProjectGroup(Guid buildProjectId) => $"build-project:{buildProjectId}";
        public static string BuildAgentPoolGroup(Guid buildAgentPoolId) => $"build-agent-pool:{buildAgentPoolId}";
        public static string BuildRunsGroup(Guid buildProjectId) => $"build-runs:{buildProjectId}";
        public static string BuildRunGroup(Guid buildRunId) => $"build-run:{buildRunId}";
        public static string AutomationActionGroup(Guid automationActionId) => $"automation-action:{automationActionId}";
        public static string DockerDaemonGroup(Guid platformId) => $"docker-daemon:{platformId}";
        public static string ContainerInfoGroup(string containerId) => $"container-info:{containerId}";
        public static string ContainerLogGroup(string containerId) => $"container-log:{containerId}";
        public static string StackLogGroup(Guid stackId) => $"stack-log:{stackId}";
        public static string ActivityGroup(string resourceType, Guid resourceId) => $"activity:{resourceType}:{resourceId}";
        public static string AlertEventsGroup => "alert-events";
        public static string AlertEventsUserGroup(Guid userId) => $"alert-events:user:{userId}";
        public static string ContainerExecGroup(string containerId, string sessionId) => $"container-exec:{containerId}:{sessionId}";
        public static string SwarmTaskExecGroup(Guid platformId, string taskId, string sessionId) =>
            $"swarm-task-exec:{platformId:D}:{taskId}:{sessionId}";
        public static string ContainersGroup(Guid platformId) => $"containers:{platformId}";
        public static string ImagesGroup(Guid platformId) => $"images:{platformId}";
    }

    public static class GrpcRequestMetadata
    {
        public const string TimestampHeaderKey = "x-timestamp-bin";
        public const string NonceHeaderKey = "x-nonce-bin";
        public const string ContentHashHeaderKey = "x-content-sha256-bin";
        public const string SignatureHeaderKey = "x-signature-bin";

        public const int TimestampSize = sizeof(long);
        public const int NonceSize = 16;
        public const int Sha256Size = 32;

        public const int AllowedClockSkewSeconds = 60;
    }
    
    public const string LocalDockerHostUrl = "http://localhost.docker";
    public const string JwtFilePath = "./data/jwtsecret";
    public const string SecretEncryptionKeyFilePath = "./data/secret-encryption-key";
    public const string StacksDir = "/app/data/stacks";

    public const string PrivateKeyFile = "./data/keys/id_ed25519";
    public const string PublicKeyFile = "./data/keys/id_ed25519.pub";
    public const string NonceHeaderKey = "x-nonce-bin";
    public const string SignatureHeaderKey = "x-signature-bin";
    public const string DataProtectionKeysPath = "./data/keys/dataprotection";

    public const string AccessToken = "access_token";
    public const string RefreshToken = "refresh_token";
    public const string MfaChallenge = "citadel_mfa_challenge";
    public const string MfaSetup = "citadel_mfa_setup";
    public static readonly string SystemName = "System";

    public static readonly string CompatibilityVersion = GetMajorMinor(ThisAssembly.AssemblyInformationalVersion);

    public static readonly string DefaultRegistryName = "Docker Hub";
    public static readonly Guid DefaultRegistryId = Guid.Parse("00000000-0000-0000-0000-000000000100");

    public static readonly Guid SystemId = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public static readonly Guid DefaultAdminId = Guid.Parse("00000000-0000-0000-0000-000000000002");
    public static readonly Guid TeamActorId = Guid.Parse("00000000-0000-0000-0000-000000000003");

    private static string GetMajorMinor(string version)
    {
        var span = version.AsSpan();
        var dot1 = span.IndexOf('.');
        if (dot1 < 0) return "0.0";

        span = span[(dot1 + 1)..];
        var dot2 = span.IndexOf('.');
        var end = dot2 >= 0 ? dot2 : span.Length;

        return string.Concat(version.AsSpan(0, dot1), ".", span[..end]);
    }

    public static class CacheKeys
    {
        public static string ActorScope(Guid userId) => $"actor-scope:{userId}";
        public static string PermIndex(Guid userId) => $"perm-index:{userId}";
        public static string Permission(Guid userId, int resourceType, string resourceId) => $"perm:{userId}:{resourceType}:{resourceId}";
        public static string UserRoles(Guid userId) => $"user-roles:{userId}";
    }
}

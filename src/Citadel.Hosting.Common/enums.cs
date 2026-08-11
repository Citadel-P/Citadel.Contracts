namespace Hosting.Common;

public enum ResourceType
{
    Platform,
    Deployment,
    Stack,

    Registry,
    GitRepository,
    GitAccount,

    Alert,
    AlertChannel,

    User,
    Team,
    Role,

    Binding,
    Tag,
    AutomationAction,
    License,
    BackupRepository,
    BackupPolicy,
    Volume,
    Build,
    BuildAgentPool,
    SwarmService,
}

public enum PermissionLevel
{
    None = 0,
    Read = 1 << 0,
    Write = 1 << 1,
    Execute = 1 << 2,
}

public enum SpecificPermission
{
    None = 0,
    Logs = 1 << 0,
    Inspect = 1 << 1,
    Apply = 1 << 2,
    Pull = 1 << 3,
    Terminal = 1 << 4,
    ResourceBindings = 1 << 5,
    Releases = 1 << 6,
    Restore = 1 << 7,
    Browse = 1 << 8,
    Download = 1 << 9,
    ManageNodeAgents = 1 << 10,
}

public enum ResourceAction
{
    View,
    Create,
    Update,
    Delete,
    Apply,
    Pull,
    Terminal,
    Log
}

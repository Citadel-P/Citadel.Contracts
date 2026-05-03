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
}

public enum ResourceAction
{
    View,
    Create,
    Update,
    Delete,
    Apply,
    Pull,
    Exec,
    Log
}
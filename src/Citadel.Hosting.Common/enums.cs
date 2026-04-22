namespace Hosting.Common;

public enum ResourceType
{
    User,
    Team,
    Role,
    Platform,
    Deployment,
    Stack,

    GitRepository,
    GitAccount,
    Registry,

    Alert,
    AlertChannel,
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
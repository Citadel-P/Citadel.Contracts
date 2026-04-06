namespace Hosting.Common;

public enum ResourceType
{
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
    Pull
}
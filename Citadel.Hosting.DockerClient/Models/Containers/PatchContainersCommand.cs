namespace Hosting.DockerClient.Models.Containers;

public sealed record PatchContainersCommand(string[] ContainersIds, ContainerAction Action);

public enum ContainerAction
{
    START = 0,
    RESTART,
    STOP,
    PAUSE,
    UNPAUSE
}
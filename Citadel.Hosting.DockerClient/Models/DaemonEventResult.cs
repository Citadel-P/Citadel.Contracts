namespace Hosting.DockerClient.Models;

public sealed record DaemonEventResult(
    string Id,
    string Action, 
    string ContainerId,
    EventMessageType Type,
    ContainerResult Container);
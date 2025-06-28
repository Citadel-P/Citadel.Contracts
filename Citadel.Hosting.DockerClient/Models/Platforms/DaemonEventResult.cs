using Hosting.DockerClient.Models.Containers;

namespace Hosting.DockerClient.Models.Platforms;

public sealed record DaemonEventResult(
    string Id,
    string Action, 
    string ContainerId,
    EventMessageType Type,
    ContainerResult Container);
using Hosting.DockerClient.Models.Containers;

namespace Hosting.DockerClient.Models.Platforms;

public sealed class DaemonEventResult (
    string id,
    string action,
    string containerId,
    EventMessageType type,
    ContainerResult container)
{
    public string Id { get; set; } = id;
    public string Action { get; set; } = action;
    public string ContainerId { get; set; } = containerId;
    public EventMessageType Type { get; set; } = type;
    public ContainerResult Container { get; set; } = container;

    public void Reset()
    {
        Id = default!;
        Action = default!;
        ContainerId = default!;
        Type = default;
        Container = default!;
    }

    public void ReInitialize(
        string id,
        string action,
        string containerId,
        EventMessageType type,
        ContainerResult container)
    {
        Id = id;
        Type = type;
        Action = action;
        Container = container;
        ContainerId = containerId;
    }
}
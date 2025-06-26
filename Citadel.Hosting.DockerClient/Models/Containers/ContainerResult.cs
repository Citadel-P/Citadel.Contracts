namespace Hosting.DockerClient.Models.Containers;

public sealed record ContainerResult(
    string Id,
    string? Name = null,
    string? Image = null,
    string? Stack = null,
    long? Created = null,
    string? Status = null,
    string? ImageID = null,
    IEnumerable<Port>? Ports = null,
    ContainerSummaryState? State = null,
    ContainerStatResult? ContainerStat = null
    );

public sealed record ContainerStatResult(
    double MemoryLimit,
    double MemoryUsage,
    double CpuUsage,
    double RxBytes,
    double TxBytes
    );
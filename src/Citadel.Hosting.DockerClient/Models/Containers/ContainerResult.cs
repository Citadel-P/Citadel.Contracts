namespace Hosting.DockerClient.Models.Containers;

public sealed record ContainerResult (
    string Id,
    string? Name = null,
    string? Image = null,
    string? Stack = null,
    long? Created = null,
    string? Status = null,
    string? ImageID = null,
    IDictionary<string, IReadOnlyList<PortBinding>>? Ports = null,
    ContainerSummaryState? State = null,
    ContainerStatResult? ContainerStat = null);

public record struct ContainerStatResult (
    long MemoryLimit, 
    long MemoryActive, 
    long MemoryCache, 
    long CpuUsage, 
    long RxBytes,
    long TxBytes);
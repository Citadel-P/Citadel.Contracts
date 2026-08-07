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
    ContainerStatResult? ContainerStat = null,
    Guid? StackId = null,
    bool IsSystem = false,
    string? SystemRole = null,
    bool HasCitadelOwnershipLabels = false,
    bool IsSwarmTask = false);

public record struct ContainerStatResult (
    double MemoryLimit,
    double MemoryActive,
    double MemoryCache,
    double CpuUsage,
    double RxBytes,
    double TxBytes)
{
    internal static readonly ContainerStatResult Empty = new(0, 0, 0, 0, 0, 0);
};

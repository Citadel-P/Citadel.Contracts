namespace Hosting.DockerClient.Models.Containers;

public sealed class ContainerResult (
    string id,
    string? name = null,
    string? image = null,
    string? stack = null,
    long? created = null,
    string? status = null,
    string? imageID = null,
    IDictionary<string, IReadOnlyList<PortBinding>>? ports = null,
    ContainerSummaryState? state = null,
    ContainerStatResult? containerStat = null)
{
    public ContainerResult() : this(string.Empty) { } // Parameterless constructor for object pooling

    public string Id { get; private set; } = id;
    public string? Name { get; private set; } = name;
    public string? Image { get; private set; } = image;
    public string? Stack { get; private set; } = stack;
    public long? Created { get; private set; } = created;
    public string? Status { get; private set; } = status;
    public string? ImageID { get; private set; } = imageID;
    public IDictionary<string, IReadOnlyList<PortBinding>>? Ports { get; private set; } = ports;
    public ContainerSummaryState? State { get; private set; } = state;
    public ContainerStatResult? ContainerStat { get; private set; } = containerStat;

    public void ReInitialize(
        string id,
        string? name = null,
        string? image = null,
        string? stack = null,
        long? created = null,
        string? status = null,
        string? imageID = null,
        IDictionary<string, IReadOnlyList<PortBinding>>? ports = null,
        ContainerSummaryState? state = null,
        ContainerStatResult? containerStat = null)
    {
        Id = id;
        Name = name;
        Image = image;
        Stack = stack;
        Created = created;
        Status = status;
        ImageID = imageID;
        Ports = ports;
        State = state;
        ContainerStat = containerStat;
    }

    public void AppendStats(ContainerStatResult stats)
    {
        ContainerStat = stats;
    }
}

public sealed class ContainerStatResult (double memoryLimit, double memoryActive, double memoryCache, double cpuUsage, double rxBytes, double txBytes)
{
    public double MemoryLimit { get; private set; } = memoryLimit;
    public double MemoryActive { get; private set; } = memoryActive;
    public double MemoryCache { get; private set; } = memoryCache;
    public double CpuUsage { get; private set; } = cpuUsage;
    public double RxBytes { get; private set; } = rxBytes;
    public double TxBytes { get; private set; } = txBytes;

    public void Reset()
    {
        MemoryLimit = 0;
        MemoryActive = 0;
        MemoryCache = 0;
        CpuUsage = 0;
        RxBytes = 0;
        TxBytes = 0;
    }

    public void ReInitialize(
        double memoryLimit, 
        double memoryActive, 
        double memoryCache
        , 
        double cpuUsage, 
        double rxBytes, 
        double txBytes)
    {
        MemoryLimit = memoryLimit;
        MemoryActive = memoryActive;
        MemoryCache = memoryCache;
        CpuUsage = cpuUsage;
        RxBytes = rxBytes;
        TxBytes = txBytes;
    }
}
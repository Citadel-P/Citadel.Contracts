namespace Contracts.Broker.Models;

using System.Text.Json.Serialization;

public sealed class ContainerStatMessage
{
    /// <summary>
    /// Get or Set the total memory used by the container
    /// </summary>
    [JsonPropertyName("memoryUsage")]
    public double MemoryUsage { get; set; }

    /// <summary>
    /// Get or Set the total cpu used by container
    /// </summary>
    [JsonPropertyName("cpuUsage")]
    public double CpuUsage { get; set; }

    /// <summary>
    /// The memory limit of the container
    /// </summary>
    [JsonPropertyName("memoryLimit")]
    public double MemoryLimit { get; set; }

    /// <summary>
    /// Received bytes
    /// </summary>
    public ulong RxBytes { get; set; }

    /// <summary>
    /// Transmitted bytes
    /// </summary>
    public ulong TxBytes { get; set; }
}
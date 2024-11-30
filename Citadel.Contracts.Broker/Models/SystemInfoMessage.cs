using EasyNetQ;
using System.Text.Json.Serialization;
using Contracts.Broker.EventMessaging;

namespace Contracts.Broker.Models;

[Queue("AGENT.SYSTEM.INF", ExchangeName = "EXC.AGENT.SYSTEM")]
public sealed class SystemInfoMessage : IRoutingEvent
{
    public const string ForTopic = "EVT.AGENT.SYSTEM.INF";

    /// <summary>
    /// The Docker daemon ID, it identifies the agent instance in Citadel Api
    /// </summary>
    [JsonPropertyName("id")]
    public string ID { get; set; }

    /// <summary>
    /// Get or Set the datetime in which this message is sent (should be in UTC)
    /// </summary>
    [JsonPropertyName("created")]
    public long Created { get; set; }

    /// <summary>
    /// Get or Set the total memory used by all running containers
    /// </summary>
    [JsonPropertyName("memoryUsage")]
    public double MemoryUsage { get; set; }

    /// <summary>
    /// Get or Set the total cpu used by all running containers
    /// </summary>
    [JsonPropertyName("cpuUsage")]
    public double CpuUsage { get; set; }

    [JsonPropertyName("rxBytes")]
    public double? RxBytes { get; set; }

    [JsonPropertyName("txBytes")]
    public double? TxBytes { get; set; }

    /// <summary>
    /// Get or Set the networks count (only networks that are in use, dangling one's should not be included in the count)
    /// </summary>
    [JsonPropertyName("networksCount")]
    public short NetworksCount { get; set; }

    /// <summary>
    /// Get or Set the volumes count (only volumes that are in use, dangling one's should not be included in the count)
    /// </summary>
    [JsonPropertyName("volumesCount")]
    public short VolumesCount { get; set; }

    [JsonPropertyName("agentVersion")]
    public string AgentVersion { get; set; }

    [JsonPropertyName("containers")]
    public long Containers { get; set; }

    [JsonPropertyName("containersRunning")]
    public long ContainersRunning { get; set; }

    [JsonPropertyName("containersPaused")]
    public long ContainersPaused { get; set; }

    [JsonPropertyName("containersStopped")]
    public long ContainersStopped { get; set; }

    [JsonPropertyName("images")]
    public long Images { get; set; }

    [JsonPropertyName("driver")]
    public string Driver { get; set; }

    [JsonPropertyName("driverStatus")]
    public IList<string[]> DriverStatus { get; set; }

    [JsonPropertyName("operatingSystem")]
    public string OperatingSystem { get; set; }

    [JsonPropertyName("osVersion")]
    public string OSVersion { get; set; }

    [JsonPropertyName("osType")]
    public string OSType { get; set; }

    [JsonPropertyName("architecture")]
    public string Architecture { get; set; }

    [JsonPropertyName("nCPU")]
    public long NCPU { get; set; }

    [JsonPropertyName("memTotal")]
    public long MemTotal { get; set; }

    [JsonPropertyName("serverVersion")]
    public string ServerVersion { get; set; }

    [JsonPropertyName("swarm")]
    public SwarmInfoMessage Swarm { get; set; }

    [JsonIgnore]
    public string Topic => ForTopic;
}
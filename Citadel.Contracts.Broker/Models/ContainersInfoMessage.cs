using System.Text.Json.Serialization;
using Contracts.Broker.EventMessaging;
using EasyNetQ;

namespace Contracts.Broker.Models;

[Queue("AGENT.CONTAINERS.INF", ExchangeName = "EXC.AGENT.CONTAINER")]
public sealed class ContainersInfoMessage : IRoutingEvent
{
    public const string ForTopic = "EVT.AGENT.CONTAINERS.INF";

    /// <summary>
    /// The Docker daemon ID, it identifies the agent instance in Citadel Api
    /// </summary>
    [JsonPropertyName("id")]
    public string ID { get; set; }

    /// <summary>
    /// Get or Set the datetime in which this message is sent (should be in UTC)
    /// </summary>
    [JsonPropertyName("createdAtUtc")]
    public DateTime CreatedAtUtc { get; set; }

    [JsonPropertyName("containerListMessages")]
    public IList<ContainerListMessage> ContainerListMessages { get; set; }

    [JsonIgnore]
    public string Topic => ForTopic;
}
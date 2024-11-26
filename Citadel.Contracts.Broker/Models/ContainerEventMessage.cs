using System.Text.Json.Serialization;
using Contracts.Broker.EventMessaging;
using EasyNetQ;

namespace Contracts.Broker.Models;

[Queue("AGENT.CONTAINER.EVT", ExchangeName = "EXC.AGENT.CONTAINER")]
public sealed class ContainerEventMessage : IRoutingEvent
{
    public const string ForTopic = "EVT.AGENT.CONTAINER.EVT";

    [JsonPropertyName("id")]
    public string ID { get; set; }

    [JsonPropertyName("action")]
    public string Action { get; set; }

    [JsonPropertyName("containerId")]
    public string ContainerId { get; set; }

    [JsonPropertyName("containerInfo")]
    public ContainerInfoMessage ContainerInfo { get; set; }

    [JsonIgnore]
    public string Topic => ForTopic;

}
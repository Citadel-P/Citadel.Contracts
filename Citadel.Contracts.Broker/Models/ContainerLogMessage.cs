using System.Text.Json.Serialization;
using Contracts.Broker.EventMessaging;
using EasyNetQ;

namespace Contracts.Broker.Models;

[Queue("AGENT.CONTAINERS.LOG", ExchangeName = "EXC.AGENT.CONTAINER")]
public class ContainerLogMessage : IRoutingEvent
{
    public const string ForTopic = "EVT.AGENT.CONTAINERS.LOG";

    [JsonPropertyName("containerId")]
    public string ContainerId { get; set; }

    [JsonPropertyName("requestId")]
    public string RequestId { get; set; }

    [JsonPropertyName("messages")]
    public List<string> Messages { get; set; }

    public string ID { get; set; }

    [JsonIgnore]
    public string Topic => ForTopic;

}

using System.Text.Json.Serialization;

namespace Contracts.Broker.EventMessaging;

/// <summary>
/// Mark a RabbitMQ message as routed to queue by topic
/// </summary>
public interface IRoutingEvent
{
    /// <summary>
    /// Topic name, used by the subscriber to create the binding-key between queue and exchange
    /// </summary>
    string Topic { get; }

    /// <summary>
    /// The Docker daemon ID, it identifies the agent instance in Citadel Api
    /// </summary>
    [JsonPropertyName("id")]
    public string ID { get; set; }
}
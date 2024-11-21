using System.Text.Json.Serialization;
using Contracts.Broker.EventMessaging;
using EasyNetQ;

namespace Contracts.Broker.Models;

/// <summary>
/// Holds data about an event occurred in Daemon <see cref="https://docs.docker.com/engine/api/v1.43/#tag/System/operation/SystemEvents"/>
/// </summary>
[Queue("AGENT.DAEMON.EVT", ExchangeName = "EXC.DAEMON.EVENT")]
public sealed class EventMessage : IRoutingEvent
{
    public const string ForTopic = "EVT.DAEMON.EVENT";

    /// <summary>
    /// The Docker daemon ID, it identifies the agent instance in Citadel Api
    /// </summary>
    [JsonPropertyName("id")]
    public string ID { get; set; }

    /// <summary>
    /// The type of object emitting the event
    /// </summary>
    [JsonPropertyName("type")]
    public string Type { get; set; }

    /// <summary>
    /// The type of event
    /// </summary>
    [JsonPropertyName("action")]
    public string Action { get; set; }

    /// <summary>
    /// Scope of the event. Engine events are local scope. Cluster (Swarm) events are swarm scope.
    /// </summary>
    [JsonPropertyName("scope")]
    public string Scope { get; set; }

    /// <summary>
    /// Actor describes something that generates events, like a container, network, or a volume.
    /// </summary>
    [JsonPropertyName("actor")]
    public Actor Actor { get; set; }

    [JsonIgnore]
    public string Topic => ForTopic;
}

public class Actor
{
    /// <summary>
    /// The ID of the object emitting the event
    /// </summary>
    [JsonPropertyName("id")]
    public string Id { get; set; }

    /// <summary>
    /// Various key/value attributes of the object, depending on its type.
    /// </summary>
    [JsonPropertyName("attributes")]
    public IDictionary<string, string> Attributes { get; set; }
}
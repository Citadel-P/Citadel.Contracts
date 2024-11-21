using System.Text.Json.Serialization;
using Contracts.Broker.Models;

namespace Contracts.Broker.EventMessaging.SerializeContext;

/// <summary>
/// Contains the broker models that will be source generated to speed up (de)serialization process
/// </summary>
[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(SystemInfoMessage))]
[JsonSerializable(typeof(SwarmInfoMessage))]
[JsonSerializable(typeof(SwarmPeerMessage))]
[JsonSerializable(typeof(ContainersInfoMessage))]
[JsonSerializable(typeof(List<ContainerListMessage>))]
[JsonSerializable(typeof(ContainerStatMessage))]
[JsonSerializable(typeof(PortMessage))]
[JsonSerializable(typeof(SummaryNetworkSettingsMessage))]
[JsonSerializable(typeof(EndpointSettingsMessage))]
[JsonSerializable(typeof(EventMessage))]
[JsonSerializable(typeof(Actor))]
[JsonSerializable(typeof(ContainerLogMessage))]
internal partial class BrokerJsonContext : JsonSerializerContext
{
}
namespace Contracts.Broker.Models;

using System.Text.Json.Serialization;

public sealed class SummaryNetworkSettingsMessage
{
    [JsonPropertyName("networks")]
    public IDictionary<string, EndpointSettingsMessage> Networks { get; set; }
}
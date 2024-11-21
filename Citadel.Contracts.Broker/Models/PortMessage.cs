namespace Contracts.Broker.Models;

using System.Text.Json.Serialization;

public sealed class PortMessage
{
    [JsonPropertyName("ip")]
    public string IP { get; set; }

    [JsonPropertyName("privatePort")]
    public ushort PrivatePort { get; set; }

    [JsonPropertyName("publicPort")]
    public ushort PublicPort { get; set; }

    [JsonPropertyName("type")]
    public string Type { get; set; }
}
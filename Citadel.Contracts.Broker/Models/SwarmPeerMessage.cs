namespace Contracts.Broker.Models;

using System.Text.Json.Serialization;

public sealed class SwarmPeerMessage
{
    [JsonPropertyName("nodeID")]
    public string NodeID { get; set; }

    [JsonPropertyName("addr")]
    public string Addr { get; set; }
}
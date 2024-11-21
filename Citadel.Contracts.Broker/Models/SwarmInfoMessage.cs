namespace Contracts.Broker.Models;

using System.Text.Json.Serialization;

public sealed class SwarmInfoMessage
{
    [JsonPropertyName("nodeID")]
    public string NodeID { get; set; }

    [JsonPropertyName("nodeAddr")]
    public string NodeAddr { get; set; }

    [JsonPropertyName("localNodeState")]
    public string LocalNodeState { get; set; }

    [JsonPropertyName("controlAvailable")]
    public bool ControlAvailable { get; set; }

    [JsonPropertyName("error")]
    public string Error { get; set; }

    [JsonPropertyName("remoteManagers")]
    public IList<SwarmPeerMessage> RemoteManagers { get; set; }

    [JsonPropertyName("nodes")]
    public long Nodes { get; set; }

    [JsonPropertyName("managers")]
    public long Managers { get; set; }
}
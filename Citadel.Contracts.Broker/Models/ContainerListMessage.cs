namespace Contracts.Broker.Models;

using System.Text.Json.Serialization;

public sealed class ContainerListMessage
{
    [JsonPropertyName("id")]
    public string Id { get; set; }

    [JsonPropertyName("names")]
    public IList<string> Names { get; set; }

    [JsonPropertyName("image")]
    public string Image { get; set; }

    [JsonPropertyName("imageID")]
    public string ImageID { get; set; }

    [JsonPropertyName("command")]
    public string Command { get; set; }

    [JsonPropertyName("created")]
    public int Created { get; set; }

    [JsonPropertyName("ports")]
    public IList<PortMessage> Ports { get; set; }

    [JsonPropertyName("sizeRw")]
    public long SizeRw { get; set; }

    [JsonPropertyName("sizeRootFs")]
    public long SizeRootFs { get; set; }

    [JsonPropertyName("state")]
    public string State { get; set; }

    [JsonPropertyName("containerStat")]
    public ContainerStatMessage ContainerStat { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; }

    //[JsonPropertyName("NetworkSettings")]
    //public SummaryNetworkSettingsMessage NetworkSettings { get; set; }

    [JsonPropertyName("labels")]
    public IDictionary<string, string> Labels { get; set; }
}
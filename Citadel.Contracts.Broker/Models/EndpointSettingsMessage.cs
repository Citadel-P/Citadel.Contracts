namespace Contracts.Broker.Models;

using System.Text.Json.Serialization;

public sealed class EndpointSettingsMessage
{
    [JsonPropertyName("links")]
    public IList<string> Links { get; set; }

    [JsonPropertyName("aliases")]
    public IList<string> Aliases { get; set; }

    [JsonPropertyName("networkID")]
    public string NetworkID { get; set; }

    [JsonPropertyName("endpointID")]
    public string EndpointID { get; set; }

    [JsonPropertyName("gateway")]
    public string Gateway { get; set; }

    [JsonPropertyName("iPAddress")]
    public string IPAddress { get; set; }

    [JsonPropertyName("iPPrefixLen")]
    public long IPPrefixLen { get; set; }

    [JsonPropertyName("iPv6Gateway")]
    public string IPv6Gateway { get; set; }

    [JsonPropertyName("globalIPv6Address")]
    public string GlobalIPv6Address { get; set; }

    [JsonPropertyName("globalIPv6PrefixLen")]
    public long GlobalIPv6PrefixLen { get; set; }

    [JsonPropertyName("macAddress")]
    public string MacAddress { get; set; }

    [JsonPropertyName("driverOpts")]
    public IDictionary<string, string> DriverOpts { get; set; }
}
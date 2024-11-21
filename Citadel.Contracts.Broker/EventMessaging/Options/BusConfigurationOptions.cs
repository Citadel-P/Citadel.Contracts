using Contracts.Broker.EventMessaging.Configuration;

namespace Contracts.Broker.EventMessaging.Options;

/// <summary>
/// Options to define the BUS configuration
/// </summary>
public class BusConfigurationOptions
{
    /// <summary>
    /// Prefix for queues and exchanges
    /// </summary>
    public string BaseConvention { get; set; }

    /// <summary>
    /// Transport configuration
    /// </summary>
    public TransportConfiguration Transport { get; set; }

    /// <summary>
    /// Bus hosts
    /// </summary>
    public IEnumerable<EndPointConfiguration> Hosts { get; set; }
}

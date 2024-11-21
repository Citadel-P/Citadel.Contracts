namespace Contracts.Broker.EventMessaging.Configuration;

/// <summary>
/// Represents the Transport section of the rabbitmq config
/// </summary>
public class TransportConfiguration
{
    public string VirtualHost { get; init; }
    public int Timeout { get; init; }
    public bool PersistentMessages { get; init; }

    /// <summary>
    /// Application name interacting with bus, the productId is a suffix that will be appended to all queue names
    /// </summary>
    public string ProductId { get; init; }

    public ushort PrefetchCount { get; init; }
    public string Username { get; init; }
    public string Password { get; init; }
}
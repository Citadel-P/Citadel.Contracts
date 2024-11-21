namespace Contracts.Broker.EventMessaging.Configuration;

/// <summary>
	/// Represents the endPoint configuration of the bus
	/// </summary>
	public class EndPointConfiguration
{
    /// <summary>
    /// The host URI
    /// </summary>
    public string Host { get; set; }

    /// <summary>
    /// The port number
    /// </summary>
    public ushort Port { get; set; }

    /// <summary>
    /// The SSL server name
    /// </summary>
    public string SslServerName { get; set; }

    /// <summary>
    /// The certificate path
    /// </summary>
    public string CertPath { get; set; }
}

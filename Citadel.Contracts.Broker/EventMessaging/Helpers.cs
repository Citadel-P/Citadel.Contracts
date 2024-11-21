using System.Text.Json.Serialization;
using System.Text.Json;
using Contracts.Broker.EventMessaging.Options;
using Contracts.Broker.EventMessaging.SerializeContext;
using EasyNetQ;
using RabbitMQ.Client;

namespace Contracts.Broker.EventMessaging;

internal static class Helpers
{
    public static ConnectionConfiguration ConfigureBusConnection(BusConfigurationOptions busCfg)
    {
        if (busCfg.Hosts == null || !busCfg.Hosts.Any())
            throw new ArgumentException("The configuration should have at least 1 host");
        if (busCfg.Transport == null)
            throw new ArgumentException("The configuration should have the active transport");
        if (busCfg.BaseConvention == null)
            throw new ArgumentException("The configuration is missing the naming convention");

        List<HostConfiguration> hostConfigs = [];
        foreach (var endpoint in busCfg.Hosts)
        {
            // We manage the case where there is a RabbitMQ cluster
            if (!string.IsNullOrWhiteSpace(endpoint.Host))
            {
                HostConfiguration hostConfig = new() { Host = endpoint.Host, Port = endpoint.Port };

                // Add certificate if configured
                if (!string.IsNullOrWhiteSpace(endpoint.SslServerName))
                {
                    hostConfig.Ssl.Enabled = true;
                    hostConfig.Ssl.ServerName = endpoint.SslServerName;
                    hostConfig.Ssl.CertPath = endpoint.CertPath;
                    hostConfig.Ssl.Version = System.Security.Authentication.SslProtocols.Tls13;

                    hostConfig.Ssl.CertificateValidationCallback = (sender, certificate, chain, sslPolicyErrors) =>
                    {
                        return sslPolicyErrors == System.Net.Security.SslPolicyErrors.None;
                    };
                }

                hostConfigs.Add(hostConfig);
            }
        }

        var connConfiguration = new ConnectionConfiguration()
        {
            Hosts = hostConfigs,
            VirtualHost = busCfg.Transport.VirtualHost,
            Timeout = TimeSpan.FromSeconds(busCfg.Transport.Timeout),
            PersistentMessages = busCfg.Transport.PersistentMessages,
            Product = busCfg.Transport.ProductId,
            PrefetchCount = busCfg.Transport.PrefetchCount
        };

        // If username and password then authentication is "Plain" via username/pwd
        if (!string.IsNullOrWhiteSpace(busCfg.Transport.Username) && !string.IsNullOrWhiteSpace(busCfg.Transport.Password))
        {
            connConfiguration.AuthMechanisms = [new PlainMechanismFactory()];
            connConfiguration.UserName = busCfg.Transport.Username;
            connConfiguration.Password = busCfg.Transport.Password;
        }
        else // else external authentication (certificate)
        {
            connConfiguration.AuthMechanisms = [new ExternalMechanismFactory()];
        }

        return connConfiguration;
    }

    /// <summary>
    /// Setup the <see cref="JsonSerializerOptions"/>, will be used during (de)serialization of bus messages
    /// </summary>
    public static JsonSerializerOptions GetJsonSerializerOptions()
    {
        return new()
        {
            PropertyNameCaseInsensitive = false,
            TypeInfoResolver = BrokerJsonContext.Default,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };
    }
}
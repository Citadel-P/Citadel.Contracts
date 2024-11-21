using EasyNetQ;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Contracts.Broker.EventMessaging;

public sealed class BrockerHealthCheck(IBus bus) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        await bus.Advanced.ConnectAsync(cancellationToken);

        return bus.Advanced.IsConnected ?
                    HealthCheckResult.Healthy() :
                    HealthCheckResult.Unhealthy("Cannot connect to RabbitMq.");
    }
}

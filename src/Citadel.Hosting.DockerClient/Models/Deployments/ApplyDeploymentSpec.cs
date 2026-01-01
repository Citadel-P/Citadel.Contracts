using Hosting.Common.Extensions;
using Hosting.DockerClient.HttpClient;

namespace Hosting.DockerClient.Models.Deployments;

public sealed record ApplyDeploymentSpec(
    string ImageId,
    string? Name,
    RestartPolicyName? RestartPolicy,
    long? MemoryLimit = null,
    long? CpuQuota = null,
    int? StopTimeout = null,
    string? StopSignal = null,
    Dictionary<string, string>? Labels = null,
    List<string>? Ports = null,
    List<string>? EnvVars = null,
    List<string>? Volumes = null,
    List<string>? Networks = null,
    List<string>? Command = null
    )
{
    internal Body MapToRequestBody()
    {
        var portBinding = new PortMap();
        foreach (var port in Ports ?? [])
        {
            var parts = port.Split('-');

            if (parts.Length == 2)
            {
                var hostPort = parts[0];
                var containerPort = parts[1];
                portBinding.Add(containerPort, [new PortBinding() { HostPort = hostPort }]);
            }
        }

        return new Body()
        {
            Image = ImageId,
            HostConfig = new HostConfig()
            {
                PortBindings = portBinding,
                Memory = MemoryLimit,
                CpuPeriod = 100000,
                CpuQuota = CpuQuota == 0 ? null : CpuQuota,
                RestartPolicy = RestartPolicy is not null ? new RestartPolicy() { Name = RestartPolicy.Value } : null,
            },
            StopSignal = StopSignal,
            StopTimeout = StopTimeout,
            Labels = Labels,
            Env = EnvVars.NullIfEmpty(),
            Volumes = Volumes.NullIfEmpty()?.ToDictionary(c => c, c => new EmptyStruct()),
            NetworkingConfig = new NetworkingConfig() { EndpointsConfig = Networks?.ToDictionary(k => k, v => new EndpointSettings()) },
            Cmd = Command.NullIfEmpty()
        };
    }
}

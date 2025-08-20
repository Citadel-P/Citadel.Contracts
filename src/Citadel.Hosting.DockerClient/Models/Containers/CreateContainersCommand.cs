using Hosting.Common.Extensions;
using Hosting.DockerClient.HttpClient;

namespace Hosting.DockerClient.Models.Containers;

public sealed record CreateContainersCommand(
    string ImageId,
    string? Name,
    string? WorkingDir,
    string? User,
    long? MemoryLimit,
    long? CpuQuota,
    long? MemoryReservation,
    bool? AutoRemove,
    RestartPolicyName? RestartPolicy,
    Dictionary<string, string>? Labels,
    List<string>? EnvVars,
    List<string>? Ports,
    List<string>? Volumes,
    List<string>? Networks,
    List<string>? EntryPoint,
    List<string>? Command)
{
    internal Body MapToCreateContainerBody()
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

        var networkingConfig = new NetworkingConfig();
        foreach (var network in Networks ?? [])
        {
            networkingConfig.EndpointsConfig ??= new Dictionary<string, EndpointSettings>();
            networkingConfig.EndpointsConfig.Add(network, new EndpointSettings());
        }

        return new Body() { 
            Image = ImageId,
            WorkingDir = WorkingDir.NullIfEmpty(),
            User = User.NullIfEmpty(),
            HostConfig = new HostConfig() {
                PortBindings = portBinding,
                Memory = MemoryLimit,
                MemoryReservation = MemoryReservation == 0 ? null : MemoryReservation,
                CpuPeriod = 100000,
                CpuQuota = CpuQuota == 0 ? null : CpuQuota,
                AutoRemove = AutoRemove ?? false,
                RestartPolicy = RestartPolicy is not null ? new RestartPolicy() { Name = RestartPolicy.Value } : null,
            },
            Labels = Labels,
            Env = EnvVars.NullIfEmpty(),
            Volumes = Volumes.NullIfEmpty()?.ToDictionary(c => c, c => new EmptyStruct()),
            NetworkingConfig = networkingConfig,
            Entrypoint = EntryPoint.NullIfEmpty(),
            Cmd = Command.NullIfEmpty()
        };
    }
}

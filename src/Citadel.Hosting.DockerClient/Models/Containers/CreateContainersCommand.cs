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
    long? MemorySwap,
    long? PidsLimit,
    bool? AutoRemove,
    bool? Privileged,
    bool? ReadonlyRootfs,
    RestartPolicyName? RestartPolicy,
    Dictionary<string, string>? Labels,
    List<string>? EnvVars,
    List<string>? Ports,
    List<string>? Volumes,
    List<ContainerMount>? Mounts,
    List<string>? CapAdd,
    List<string>? CapDrop,
    List<string>? SecurityOpt,
    string? NetworkMode,
    Dictionary<string, EndpointSettings>? Networks,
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

        return new Body() { 
            Image = ImageId,
            WorkingDir = WorkingDir.NullIfEmpty(),
            User = User.NullIfEmpty(),
            HostConfig = new HostConfig() {
                PortBindings = portBinding,
                Mounts = Mounts?.Select(MapMount).ToList(),
                Memory = MemoryLimit,
                MemorySwap = MemorySwap,
                PidsLimit = PidsLimit,
                MemoryReservation = MemoryReservation == 0 ? null : MemoryReservation,
                CpuPeriod = 100000,
                CpuQuota = CpuQuota == 0 ? null : CpuQuota,
                AutoRemove = AutoRemove ?? false,
                Privileged = Privileged ?? false,
                ReadonlyRootfs = ReadonlyRootfs,
                CapAdd = CapAdd,
                CapDrop = CapDrop,
                SecurityOpt = SecurityOpt,
                NetworkMode = NetworkMode.NullIfEmpty(),
                RestartPolicy = RestartPolicy is not null ? new RestartPolicy() { Name = RestartPolicy.Value } : null,
            },
            Labels = Labels,
            Env = EnvVars.NullIfEmpty(),
            Volumes = Volumes.NullIfEmpty()?.ToDictionary(c => c, c => new EmptyStruct()),
            NetworkingConfig = new NetworkingConfig() { EndpointsConfig = Networks },
            Entrypoint = EntryPoint.NullIfEmpty(),
            Cmd = Command.NullIfEmpty()
        };
    }

    private static Mount MapMount(ContainerMount mount)
        => new()
        {
            Type = mount.Type switch
            {
                ContainerMountType.Volume => DockerClient.MountType.Volume,
                ContainerMountType.Bind => DockerClient.MountType.Bind,
                ContainerMountType.Tmpfs => DockerClient.MountType.Tmpfs,
                _ => DockerClient.MountType.Volume
            },
            Source = mount.Source,
            Target = mount.Target,
            ReadOnly = mount.ReadOnly
        };
}

public sealed record ContainerMount(
    ContainerMountType Type,
    string? Source,
    string Target,
    bool ReadOnly);

public enum ContainerMountType
{
    Volume,
    Bind,
    Tmpfs
}

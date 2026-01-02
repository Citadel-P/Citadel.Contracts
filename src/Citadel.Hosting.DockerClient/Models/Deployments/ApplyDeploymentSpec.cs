using Hosting.Common.Extensions;
using Hosting.DockerClient.HttpClient;

namespace Hosting.DockerClient.Models.Deployments;

public sealed record ApplyDeploymentSpec(
    string ImageId,
    string? Name,
    RestartPolicyName? RestartPolicy,
    long? MemoryLimit = null,
    long? NanoCpus = null,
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
        foreach (var mapping in PortsFromStrings(Ports ?? []))
        {
            var key = $"{mapping.ContainerPort}/{mapping.Protocol}";
            if (mapping.HostPort.HasValue)
            {
                portBinding.Add(key, [new PortBinding() { HostPort = mapping.HostPort.Value.ToString() }]);
            }
        }

        var mounts = new List<Mount>();
        foreach (var volume in VolumesFromStrings(Volumes ?? []))
        {
            mounts.Add(new Mount()
            {
                Type = volume.Type switch
                {
                    MountType.Bind => DockerClient.MountType.Bind,
                    MountType.Volume => DockerClient.MountType.Volume,
                    MountType.Tmpfs => DockerClient.MountType.Tmpfs,
                    _ => DockerClient.MountType.Bind
                },
                Source = volume.Source,
                Target = volume.Target,
                ReadOnly = volume.ReadOnly
            });
        }

        return new Body()
        {
            Image = ImageId,
            HostConfig = new HostConfig()
            {
                PortBindings = portBinding,
                Mounts = mounts,
                Memory = MemoryLimit,
                NanoCpus = NanoCpus,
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

    internal static IEnumerable<PortMapping> PortsFromStrings(List<string> portStrings)
    {
        foreach (var portString in portStrings)
        {
            yield return PortFromString(portString);
        }
    }

    internal static PortMapping PortFromString(string input)
    {
        // Default protocol
        var protocol = "tcp";

        // Split protocol
        var protoSplit = input.Split('/', 2);
        if (protoSplit.Length == 2)
            protocol = protoSplit[1];

        var portPart = protoSplit[0];

        // Split host:container
        var parts = portPart.Split(':', 2);

        int? hostPort = null;
        int containerPort;

        if (parts.Length == 2)
        {
            hostPort = int.Parse(parts[0]);
            containerPort = int.Parse(parts[1]);
        }
        else
        {
            containerPort = int.Parse(parts[0]);
        }

        return new PortMapping(
            HostPort: hostPort,
            ContainerPort: containerPort,
            Protocol: protocol
        );
    }
    internal sealed record PortMapping(int? HostPort, int ContainerPort, string Protocol);

    public enum MountType
    {
        Volume,
        Bind,
        Tmpfs
    }

    public sealed record VolumeMapping(
        MountType Type,
        string? Source,
        string Target,
        bool ReadOnly
    );

    internal static IEnumerable<VolumeMapping> VolumesFromStrings(List<string> portStrings)
    {
        foreach (var portString in portStrings)
        {
            yield return VolumeFromString(portString);
        }
    }

    public static VolumeMapping VolumeFromString(string input)
    {
        var parts = input.Split(':', StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length < 1 || parts.Length > 3)
            throw new FormatException($"Invalid volume format: {input}");

        string? source = null;
        string target;
        bool readOnly = false;

        if (parts.Length == 1)
        {
            target = parts[0];
        }
        else
        {
            source = parts[0];
            target = parts[1];
        }

        if (parts.Length == 3)
        {
            readOnly = parts[2].Equals("ro", StringComparison.OrdinalIgnoreCase);
        }

        var type = IsBindPath(source)
            ? MountType.Bind
            : MountType.Volume;

        return new VolumeMapping(
            Type: type,
            Source: source,
            Target: target,
            ReadOnly: readOnly
        );
    }

    static bool IsBindPath(string? source)
    {
        if (string.IsNullOrEmpty(source))
            return false;

        return source.StartsWith("/")
            || source.StartsWith("./")
            || source.StartsWith("../")
            || Path.IsPathRooted(source);
    }
}

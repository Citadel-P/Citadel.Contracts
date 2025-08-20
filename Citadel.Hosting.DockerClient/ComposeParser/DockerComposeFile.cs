using YamlDotNet.Serialization;

namespace Hosting.DockerClient.ComposeParser;

/// <summary>
/// Represents a Docker Compose file structure. https://github.com/compose-spec/compose-spec/blob/main/spec.md
/// </summary>
public sealed class DockerComposeFile
{
    public string? Name { get; set; }
    public string? Version { get; set; }

    public Dictionary<string, Service>? Services { get; set; }
    public Dictionary<string, NetworkDefinition>? Networks { get; set; }
    public Dictionary<string, VolumeDefinition>? Volumes { get; set; }
    public Dictionary<string, SecretDefinition>? Secrets { get; set; }
    public Dictionary<string, ConfigDefinition>? Configs { get; set; }
}

// ---------------- Services ----------------
public sealed class Service
{
    public string? Image { get; set; }
    public Build? Build { get; set; }

    [YamlMember(SerializeAs = typeof(StringOrList))]
    public StringOrList? Command { get; set; }

    [YamlMember(SerializeAs = typeof(StringOrList))]
    public StringOrList? Entrypoint { get; set; }

    [YamlMember(SerializeAs = typeof(EnvVars))]
    public EnvVars? Environment { get; set; }

    [YamlMember(Alias = "env_file")]
    public StringOrList? EnvFile { get; set; }

    [YamlMember(SerializeAs = typeof(PortsOrMappings))]
    public List<PortMapping>? Ports { get; set; }

    public List<string>? Expose { get; set; }

    [YamlMember(SerializeAs = typeof(VolumesOrMounts))]
    public List<VolumeMount>? Volumes { get; set; }

    [YamlMember(SerializeAs = typeof(ServiceNetworks))]
    public Dictionary<string, ServiceNetworkConfig>? Networks { get; set; }

    [YamlMember(Alias = "depends_on", SerializeAs = typeof(DependsOnMap))]
    public Dictionary<string, DependsOnCondition>? DependsOn { get; set; }

    public Healthcheck? Healthcheck { get; set; }
    public string? ContainerName { get; set; }
    public string? Hostname { get; set; }
    public string? Domainname { get; set; }
    public string? User { get; set; }
    [YamlMember(Alias = "working_dir")] public string? WorkingDir { get; set; }

    public bool? Tty { get; set; }
    [YamlMember(Alias = "stdin_open")] public bool? StdinOpen { get; set; }
    public bool? Init { get; set; }
    public bool? Privileged { get; set; }

    [YamlMember(Alias = "restart")] public string? RestartPolicyLegacy { get; set; }

    [YamlMember(Alias = "extra_hosts")] public List<string>? ExtraHosts { get; set; }
    public List<string>? Dns { get; set; }
    [YamlMember(Alias = "dns_search")] public List<string>? DnsSearch { get; set; }

    public List<string>? CapAdd { get; set; }
    public List<string>? CapDrop { get; set; }
    [YamlMember(Alias = "security_opt")] public List<string>? SecurityOpt { get; set; }
    public List<string>? Devices { get; set; }
    [YamlMember(Alias = "device_cgroup_rules")] public List<string>? DeviceCgroupRules { get; set; }

    public Dictionary<string, string>? Sysctls { get; set; }

    [YamlMember(SerializeAs = typeof(UlimitsMap))]
    public Dictionary<string, UlimitValue>? Ulimits { get; set; }

    [YamlMember(Alias = "tmpfs", SerializeAs = typeof(StringOrList))]
    public StringOrList? Tmpfs { get; set; }

    public Logging? Logging { get; set; }
    public Dictionary<string, string>? Labels { get; set; }

    [YamlMember(SerializeAs = typeof(SecretRefs))]
    public List<SecretRef>? Secrets { get; set; }

    [YamlMember(SerializeAs = typeof(ConfigRefs))]
    public List<ConfigRef>? Configs { get; set; }

    public Deploy? Deploy { get; set; }
    public List<string>? Profiles { get; set; }
}

// ---------------- Build ----------------
public sealed class Build
{
    public string? Context { get; set; }
    public string? Dockerfile { get; set; }
    public Dictionary<string, string>? Args { get; set; }
    public string? Target { get; set; }
    public List<string>? CacheFrom { get; set; }
    public bool? NoCache { get; set; }
    public string? Network { get; set; }
    [YamlMember(Alias = "shm_size")] public string? ShmSize { get; set; }
    [YamlMember(Alias = "extra_hosts")] public List<string>? ExtraHosts { get; set; }
    public List<string>? Labels { get; set; }
}

// ---------------- Ports ----------------
public sealed class PortMapping
{
    public string? Target { get; set; }
    public string? Published { get; set; }
    public string? Protocol { get; set; }
    public string? Mode { get; set; }
    [YamlMember(Alias = "host_ip")] public string? HostIp { get; set; }
    public string? Raw { get; set; }
}

// ---------------- Volumes (service mounts) ----------------
public sealed class VolumeMount
{
    public string? Type { get; set; }
    public string? Source { get; set; }
    public string? Target { get; set; }
    [YamlMember(Alias = "read_only")] public bool? ReadOnly { get; set; }
    public string? Consistency { get; set; }
    public BindOptions? Bind { get; set; }
    public string? Raw { get; set; }
}

public sealed class BindOptions
{
    public string? Propagation { get; set; }
    public bool? Selinux { get; set; }
}

// ---------------- Networks ----------------
public sealed class ServiceNetworkConfig
{
    public List<string>? Aliases { get; set; }
    [YamlMember(Alias = "ipv4_address")] public string? IPv4Address { get; set; }
    [YamlMember(Alias = "ipv6_address")] public string? IPv6Address { get; set; }
    public int? Priority { get; set; }
}

public sealed class NetworkDefinition
{
    public string? Name { get; set; }
    public string? Driver { get; set; }
    [YamlMember(Alias = "driver_opts")] public Dictionary<string, string>? DriverOpts { get; set; }
    public bool? Internal { get; set; }
    public bool? Attachable { get; set; }
    public Labels? Labels { get; set; }
    public ExternalRef? External { get; set; }
    public Ipam? Ipam { get; set; }
}

public sealed class Ipam
{
    public string? Driver { get; set; }
    public Dictionary<string, string>? Options { get; set; }
    public List<IpamConfig>? Config { get; set; }
}

public sealed class IpamConfig
{
    public string? Subnet { get; set; }
    [YamlMember(Alias = "ip_range")] public string? IpRange { get; set; }
    public string? Gateway { get; set; }
    [YamlMember(Alias = "aux_addresses")] public Dictionary<string, string>? AuxAddresses { get; set; }
}

// ---------------- Volumes (top-level) ----------------
public sealed class VolumeDefinition
{
    public string? Name { get; set; }
    public string? Driver { get; set; }
    [YamlMember(Alias = "driver_opts")] public Dictionary<string, string>? DriverOpts { get; set; }
    public Labels? Labels { get; set; }
    public ExternalRef? External { get; set; }
}

// ---------------- Secrets & Configs ----------------
public sealed class SecretDefinition
{
    public string? Name { get; set; }
    public string? File { get; set; }
    public ExternalRef? External { get; set; }
    public Labels? Labels { get; set; }
}

public sealed class ConfigDefinition
{
    public string? Name { get; set; }
    public string? File { get; set; }
    public ExternalRef? External { get; set; }
    public Labels? Labels { get; set; }
    [YamlMember(Alias = "template_driver")] public string? TemplateDriver { get; set; }
}

public sealed class SecretRef
{
    public string? Source { get; set; }
    public string? Target { get; set; }
    public string? Uid { get; set; }
    public string? Gid { get; set; }
    public string? Mode { get; set; }
    public string? Raw { get; set; }
}

public sealed class ConfigRef
{
    public string? Source { get; set; }
    public string? Target { get; set; }
    public string? Uid { get; set; }
    public string? Gid { get; set; }
    public string? Mode { get; set; }
    public string? Raw { get; set; }
}

// ---------------- Healthcheck & Deploy ----------------
public sealed class Healthcheck
{
    [YamlMember(SerializeAs = typeof(StringOrList))]
    public StringOrList? Test { get; set; }
    public string? Interval { get; set; }
    public string? Timeout { get; set; }
    public int? Retries { get; set; }
    [YamlMember(Alias = "start_period")] public string? StartPeriod { get; set; }
    [YamlMember(Alias = "start_interval")] public string? StartInterval { get; set; }
}

public sealed class Deploy
{
    public string? Mode { get; set; }
    public int? Replicas { get; set; }
    [YamlMember(Alias = "endpoint_mode")] public string? EndpointMode { get; set; }
    public Resources? Resources { get; set; }
    [YamlMember(Alias = "restart_policy")] public RestartPolicy? RestartPolicy { get; set; }
    public Placement? Placement { get; set; }
    [YamlMember(Alias = "update_config")] public UpdateConfig? UpdateConfig { get; set; }
    [YamlMember(Alias = "rollback_config")] public UpdateConfig? RollbackConfig { get; set; }
    public Dictionary<string, string>? Labels { get; set; }
}

public sealed class Resources
{
    public ResourceSpec? Limits { get; set; }
    public ResourceSpec? Reservations { get; set; }
}

public sealed class ResourceSpec
{
    public string? Cpus { get; set; }
    public string? Memory { get; set; }
}

public sealed class RestartPolicy
{
    public string? Condition { get; set; }
    public string? Delay { get; set; }
    [YamlMember(Alias = "max_attempts")] public int? MaxAttempts { get; set; }
    public string? Window { get; set; }
}

public sealed class Placement
{
    public List<string>? Constraints { get; set; }
    [YamlMember(Alias = "max_replicas_per_node")] public int? MaxReplicasPerNode { get; set; }
    public List<PlacementPreference>? Preferences { get; set; }
}

public sealed class PlacementPreference
{
    public string? Spread { get; set; }
}

public sealed class UpdateConfig
{
    public int? Parallelism { get; set; }
    public string? Delay { get; set; }
    [YamlMember(Alias = "failure_action")] public string? FailureAction { get; set; }
    public string? Monitor { get; set; }
    [YamlMember(Alias = "max_failure_ratio")] public string? MaxFailureRatio { get; set; }
    public string? Order { get; set; }
}

// ---------------- Common helpers ----------------
public sealed class Labels : Dictionary<string, string> { }

public sealed class ExternalRef
{
    public bool Enabled { get; set; }
    public string? Name { get; set; }
}

public sealed class DependsOnCondition
{
    public string? Condition { get; set; }
}

public sealed class UlimitValue
{
    public long? Soft { get; set; }
    public long? Hard { get; set; }
}
public class Logging
{
    public string? Driver { get; set; }
    public Dictionary<string, string>? Options { get; set; }
}

// Union-like types
public sealed class StringOrList : List<string> { }
public sealed class EnvVars : Dictionary<string, string> { }
public sealed class PortsOrMappings : List<PortMapping> { }
public sealed class VolumesOrMounts : List<VolumeMount> { }
public sealed class DependsOnMap : Dictionary<string, DependsOnCondition> { }
public sealed class ServiceNetworks : Dictionary<string, ServiceNetworkConfig> { }
public sealed class SecretRefs : List<SecretRef> { }
public sealed class ConfigRefs : List<ConfigRef> { }
public sealed class UlimitsMap : Dictionary<string, UlimitValue> { }

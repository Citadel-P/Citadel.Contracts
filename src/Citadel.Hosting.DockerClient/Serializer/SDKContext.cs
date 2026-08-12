using Hosting.Common.Converters;
using Hosting.DockerClient.HttpClient;
using Hosting.DockerClient.Services;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Hosting.DockerClient.Serializer;

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default, UseStringEnumConverter = true)]
[JsonSerializable(typeof(string[]))]
[JsonSerializable(typeof(ContainerSummary))]
[JsonSerializable(typeof(Port))]
[JsonSerializable(typeof(HostConfig2))]
[JsonSerializable(typeof(NetworkSettings2))]
[JsonSerializable(typeof(MountPoint))]
[JsonSerializable(typeof(ICollection<MountPoint>))]
[JsonSerializable(typeof(EndpointSettings))]
[JsonSerializable(typeof(EndpointIPAMConfig))]
[JsonSerializable(typeof(EndpointSettings))]
[JsonSerializable(typeof(ContainerStatsResponse))]
[JsonSerializable(typeof(ContainerPidsStats))]
[JsonSerializable(typeof(ContainerBlkioStats))]
[JsonSerializable(typeof(ContainerStorageStats))]
[JsonSerializable(typeof(ContainerCPUStats))]
[JsonSerializable(typeof(ContainerMemoryStats))]
[JsonSerializable(typeof(ContainerBlkioStatEntry))]
[JsonSerializable(typeof(ContainerCPUUsage))]
[JsonSerializable(typeof(Anonymous2))]
[JsonSerializable(typeof(NamedResourceSpec))]
[JsonSerializable(typeof(DiscreteResourceSpec))]
[JsonSerializable(typeof(ICollection<ContainerSummary>))]
[JsonSerializable(typeof(ContainerInspectResponse))]
[JsonSerializable(typeof(DriverData))]
[JsonSerializable(typeof(ContainerState))]
[JsonSerializable(typeof(HostConfig))]
[JsonSerializable(typeof(LogConfig))]
[JsonSerializable(typeof(PortMap))]
[JsonSerializable(typeof(Dictionary<string, ICollection<PortBinding>>))]
[JsonSerializable(typeof(PortBinding))]
[JsonSerializable(typeof(RestartPolicy))]
[JsonSerializable(typeof(Resources))]
[JsonSerializable(typeof(ICollection<BlkioWeightDevice>))]
[JsonSerializable(typeof(BlkioWeightDevice))]
[JsonSerializable(typeof(ThrottleDevice))]
[JsonSerializable(typeof(DeviceMapping))]
[JsonSerializable(typeof(DeviceRequest))]
[JsonSerializable(typeof(Ulimits))]
[JsonSerializable(typeof(Mount))]
[JsonSerializable(typeof(BindOptions))]
[JsonSerializable(typeof(VolumeOptions))]
[JsonSerializable(typeof(DriverConfig))]
[JsonSerializable(typeof(NetworkStats))]
[JsonSerializable(typeof(ContainerCreateResponse))]
[JsonSerializable(typeof(Body))]
[JsonSerializable(typeof(IExecSession))]
[JsonSerializable(typeof(ExecConfig))]
[JsonSerializable(typeof(ExecStartConfig))]
[JsonSerializable(typeof(ExecInspectResponse))]
[JsonSerializable(typeof(IDResponse))]
internal partial class ContainersContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(SystemInfo))]
[JsonSerializable(typeof(SystemVersion))]
[JsonSerializable(typeof(Platform2))]
[JsonSerializable(typeof(Components))]
[JsonSerializable(typeof(ICollection<Components>))]
[JsonSerializable(typeof(PluginsInfo))]
[JsonSerializable(typeof(RegistryServiceConfig))]
[JsonSerializable(typeof(GenericResources))]
[JsonSerializable(typeof(Runtime))]
[JsonSerializable(typeof(DefaultAddressPools))]
[JsonSerializable(typeof(IndexInfo))]
[JsonSerializable(typeof(SwarmInfo))]
[JsonSerializable(typeof(Swarm))]
[JsonSerializable(typeof(ICollection<Service>))]
[JsonSerializable(typeof(ICollection<Task1>))]
[JsonSerializable(typeof(Task1))]
[JsonSerializable(typeof(Node))]
[JsonSerializable(typeof(ICollection<Node>))]
[JsonSerializable(typeof(Service))]
[JsonSerializable(typeof(Body3))]
[JsonSerializable(typeof(Body4))]
[JsonSerializable(typeof(ServiceCreateResponse))]
[JsonSerializable(typeof(ServiceUpdateResponse))]
[JsonSerializable(typeof(Secret))]
[JsonSerializable(typeof(ICollection<Secret>))]
[JsonSerializable(typeof(SecretSpec))]
[JsonSerializable(typeof(Body5))]
[JsonSerializable(typeof(Config))]
[JsonSerializable(typeof(ICollection<Config>))]
[JsonSerializable(typeof(ConfigSpec))]
[JsonSerializable(typeof(Body6))]
[JsonSerializable(typeof(SwarmResourceCreateResponse))]
[JsonSerializable(typeof(PeerNode))]
[JsonSerializable(typeof(ClusterInfo))]
[JsonSerializable(typeof(ObjectVersion))]
[JsonSerializable(typeof(SystemDataUsageResponse))]
[JsonSerializable(typeof(BuildPruneResponse))]
internal partial class SystemContext : JsonSerializerContext
{
}


[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(VolumeListResponse))]
[JsonSerializable(typeof(ICollection<VolumeListResponse>))]
[JsonSerializable(typeof(Volume))]
[JsonSerializable(typeof(ClusterVolume))]
[JsonSerializable(typeof(UsageData))]
[JsonSerializable(typeof(ClusterVolumeSpec))]
[JsonSerializable(typeof(PublishStatus))]
[JsonSerializable(typeof(VolumeCreateOptions))]
[JsonSerializable(typeof(VolumePruneResponse))]
internal partial class VolumeContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(ICollection<ImageSummary>))]
[JsonSerializable(typeof(ICollection<ImageDeleteResponseItem>))]
[JsonSerializable(typeof(ImageInspect))]
[JsonSerializable(typeof(OCIDescriptor))]
[JsonSerializable(typeof(ImageConfig))]
[JsonSerializable(typeof(HealthConfig))]
[JsonSerializable(typeof(ImageData))]
[JsonSerializable(typeof(OCIPlatform))]
[JsonSerializable(typeof(Size))]
[JsonSerializable(typeof(Size2))]
[JsonSerializable(typeof(AttestationData))]
[JsonSerializable(typeof(ICollection<ImageManifestSummary>))]
[JsonSerializable(typeof(ICollection<HistoryResponseItem>))]
[JsonSerializable(typeof(DistributionInspect))]
[JsonSerializable(typeof(ImagePruneResponse))]
internal partial class ImageContext : JsonSerializerContext
{
}



[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(Network))]
[JsonSerializable(typeof(NetworkContainer))]
[JsonSerializable(typeof(ICollection<Network>))]
[JsonSerializable(typeof(NetworkCreateRequest))]
[JsonSerializable(typeof(NetworkCreateResponse))]
[JsonSerializable(typeof(ConfigReference))]
[JsonSerializable(typeof(IPAM))]
[JsonSerializable(typeof(IPAMConfig))]
[JsonSerializable(typeof(NetworkPruneResponse))]
[JsonSerializable(typeof(NetworkingConfig))]
internal partial class NetworkContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(ICollection<EventMessage>))]
[JsonSerializable(typeof(EventMessage))]
[JsonSerializable(typeof(EventActor))]
[JsonSerializable(typeof(JSONMessage))]
[JsonSerializable(typeof(JSONProgress))]
[JsonSerializable(typeof(JSONError))]
internal partial class JsonStreamContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, object>))]
[JsonSerializable(typeof(List<List<string>>))]
internal partial class CustomTypesContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(
    GenerationMode = JsonSourceGenerationMode.Default,
    Converters = [typeof(NullableEnumConverter<EventMessageType>), typeof(NullableEnumConverter<EventMessageScope>)]
)]
[JsonSerializable(typeof(EventMessage))]
[JsonSerializable(typeof(EventActor))]
[JsonSerializable(typeof(IDictionary<string, string>))]

internal partial class MonitorEventsJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(Dictionary<string, IDictionary<string, bool>>))]
[JsonSerializable(typeof(Dictionary<string, List<string>>))]
[JsonSerializable(typeof(Dictionary<string, bool>))]
public partial class FilterJsonContext : JsonSerializerContext
{
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Default)]
[JsonSerializable(typeof(JSONMessage))]
[JsonSerializable(typeof(JSONProgress))]
[JsonSerializable(typeof(JSONError))]
public partial class PullImageJsonContext : JsonSerializerContext
{
}


internal static class SDKContext
{
    public static readonly JsonSerializerOptions JsonSerializerOptions = JsonOptions();
    private static JsonSerializerOptions JsonOptions()
    {
        var serializerOptions = new JsonSerializerOptions()
        {
            PropertyNamingPolicy = null,
            PropertyNameCaseInsensitive = false,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
        };

        // Resolvers
        serializerOptions.TypeInfoResolverChain.Add(ContainersContext.Default);
        serializerOptions.TypeInfoResolverChain.Add(ImageContext.Default);
        serializerOptions.TypeInfoResolverChain.Add(SystemContext.Default);
        serializerOptions.TypeInfoResolverChain.Add(VolumeContext.Default);
        serializerOptions.TypeInfoResolverChain.Add(ContainersContext.Default);
        serializerOptions.TypeInfoResolverChain.Add(NetworkContext.Default);
        serializerOptions.TypeInfoResolverChain.Add(JsonStreamContext.Default);
        serializerOptions.TypeInfoResolverChain.Add(CustomTypesContext.Default);

        // Converters
        //serializerOptions.Converters.Add(new ObjectToInferredTypesConverter());

        serializerOptions.Converters.Add(new NullableEnumConverter<ContainerSummaryState>());
        serializerOptions.Converters.Add(new NullableEnumConverter<HostConfigCgroupnsMode>());
        serializerOptions.Converters.Add(new NullableEnumConverter<HostConfigIsolation>());
        serializerOptions.Converters.Add(new NullableEnumConverter<SystemInfoIsolation>());
        serializerOptions.Converters.Add(new NullableEnumConverter<MountType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<BindOptionsPropagation>());
        serializerOptions.Converters.Add(new NullableEnumConverter<LogConfigType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<RestartPolicyName>());
        serializerOptions.Converters.Add(new NullableEnumConverter<MountPointType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<ContainerStateStatus>());
        serializerOptions.Converters.Add(new NullableEnumConverter<EventMessageType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<EventMessageScope>());
        serializerOptions.Converters.Add(new NullableEnumConverter<VolumeScope>());
        serializerOptions.Converters.Add(new NullableEnumConverter<AccessModeScope>());
        serializerOptions.Converters.Add(new NullableEnumConverter<AccessModeAvailability>());
        serializerOptions.Converters.Add(new NullableEnumConverter<AccessModeSharing>());
        serializerOptions.Converters.Add(new NullableEnumConverter<PublishStatusState>());
        serializerOptions.Converters.Add(new NullableEnumConverter<SystemInfoCgroupDriver>());
        serializerOptions.Converters.Add(new NullableEnumConverter<SystemInfoCgroupVersion>());
        serializerOptions.Converters.Add(new NullableEnumConverter<HealthStatus>());
        serializerOptions.Converters.Add(new NullableEnumConverter<BuildCacheType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<ChangeType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<NodeState>());
        serializerOptions.Converters.Add(new NullableEnumConverter<Reachability>());
        serializerOptions.Converters.Add(new NullableEnumConverter<TaskState>());
        serializerOptions.Converters.Add(new NullableEnumConverter<LocalNodeState>());
        serializerOptions.Converters.Add(new NullableEnumConverter<Condition>());
        serializerOptions.Converters.Add(new NullableEnumConverter<ContentType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<Version>());
        serializerOptions.Converters.Add(new NullableEnumConverter<RegistryAuthFrom>());
        serializerOptions.Converters.Add(new NullableEnumConverter<PortType>());
        serializerOptions.Converters.Add(new NullableEnumConverter<NodeSpecRole>());
        serializerOptions.Converters.Add(new NullableEnumConverter<NodeSpecAvailability>());
        serializerOptions.Converters.Add(new NullableEnumConverter<EndpointPortConfigProtocol>());
        serializerOptions.Converters.Add(new NullableEnumConverter<EndpointPortConfigPublishMode>());
        serializerOptions.Converters.Add(new NullableEnumConverter<EndpointSpecMode>());
        serializerOptions.Converters.Add(new NullableEnumConverter<ImageManifestSummaryKind>());
        serializerOptions.Converters.Add(new NullableEnumConverter<BindOptionsPropagation>());
        serializerOptions.Converters.Add(new NullableEnumConverter<ContainerSpecIsolation>());
        serializerOptions.Converters.Add(new NullableEnumConverter<RestartPolicy2Condition>());
        serializerOptions.Converters.Add(new NullableEnumConverter<UpdateConfigFailureAction>());
        serializerOptions.Converters.Add(new NullableEnumConverter<UpdateConfigOrder>());
        serializerOptions.Converters.Add(new NullableEnumConverter<RollbackConfigFailureAction>());
        serializerOptions.Converters.Add(new NullableEnumConverter<RollbackConfigOrder>());
        serializerOptions.Converters.Add(new NullableEnumConverter<UpdateStatusState>());
        serializerOptions.Converters.Add(new NullableEnumConverter<InterfaceProtocolScheme>());
        serializerOptions.Converters.Add(new NullableEnumConverter<ExternalCAsProtocol>());
        serializerOptions.Converters.Add(new NullableEnumConverter<SeccompMode>());
        serializerOptions.Converters.Add(new NullableEnumConverter<AppArmorMode>());

        return serializerOptions;
    }
}

using YamlDotNet.Serialization;

namespace Hosting.DockerClient.ComposeParser;

[YamlStaticContext]
[YamlSerializable(typeof(Service))]
[YamlSerializable(typeof(NetworkDefinition))]
[YamlSerializable(typeof(VolumeDefinition))]
[YamlSerializable(typeof(SecretDefinition))]
[YamlSerializable(typeof(ConfigDefinition))]
[YamlSerializable(typeof(StringOrList))]
[YamlSerializable(typeof(EnvVars))]
[YamlSerializable(typeof(PortsOrMappings))]
[YamlSerializable(typeof(VolumesOrMounts))]
[YamlSerializable(typeof(ServiceNetworks))]
[YamlSerializable(typeof(ServiceNetworkConfig))]
[YamlSerializable(typeof(DependsOnCondition))]
[YamlSerializable(typeof(SecretRefs))]
[YamlSerializable(typeof(ConfigRefs))]
[YamlSerializable(typeof(Deploy))]
[YamlSerializable(typeof(PortMapping))]
[YamlSerializable(typeof(VolumeMount))]
[YamlSerializable(typeof(BindOptions))]
[YamlSerializable(typeof(Labels))]
[YamlSerializable(typeof(ExternalRef))]
[YamlSerializable(typeof(Ipam))]
[YamlSerializable(typeof(RestartPolicy))]
[YamlSerializable(typeof(UpdateConfig))]
[YamlSerializable(typeof(ResourceSpec))]
[YamlSerializable(typeof(Placement))]
[YamlSerializable(typeof(PlacementPreference))]
[YamlSerializable(typeof(DependsOnMap))]
[YamlSerializable(typeof(UlimitsMap))]
public partial class StaticYamlContext : YamlDotNet.Serialization.StaticContext
{
}
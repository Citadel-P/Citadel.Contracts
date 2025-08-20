using YamlDotNet.Serialization;

namespace Hosting.DockerClient.ComposeParser;

[YamlStaticContext]
[YamlSerializable(typeof(ComposeFile))]
[YamlSerializable(typeof(Service))]
[YamlSerializable(typeof(NetworkDefinition))]
[YamlSerializable(typeof(VolumeDefinition))]
[YamlSerializable(typeof(SecretDefinition))]
[YamlSerializable(typeof(ConfigDefinition))]
[YamlSerializable(typeof(ServiceNetworkConfig))]
[YamlSerializable(typeof(DependsOnCondition))]
[YamlSerializable(typeof(Deploy))]
[YamlSerializable(typeof(PortMapping))]
[YamlSerializable(typeof(VolumeMount))]
[YamlSerializable(typeof(BindOptions))]
[YamlSerializable(typeof(ExternalRef))]
[YamlSerializable(typeof(Ipam))]
[YamlSerializable(typeof(RestartPolicy))]
[YamlSerializable(typeof(UpdateConfig))]
[YamlSerializable(typeof(ResourceSpec))]
[YamlSerializable(typeof(Placement))]
[YamlSerializable(typeof(PlacementPreference))]
public partial class StaticYamlContext : StaticContext
{
    public static StaticYamlContext Instance { get; } = new StaticYamlContext();
}
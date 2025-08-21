using YamlDotNet.Serialization;

namespace Hosting.DockerClient.Compose.Parser;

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
[YamlSerializable(typeof(Resources))]
[YamlSerializable(typeof(ResourceSpec))]
[YamlSerializable(typeof(PortMapping))]
[YamlSerializable(typeof(VolumeMount))]
[YamlSerializable(typeof(BindOptions))]
[YamlSerializable(typeof(ExternalRef))]
[YamlSerializable(typeof(Ipam))]
[YamlSerializable(typeof(IpamConfig))]
[YamlSerializable(typeof(RestartPolicy))]
[YamlSerializable(typeof(UpdateConfig))]
[YamlSerializable(typeof(Placement))]
[YamlSerializable(typeof(PlacementPreference))]
public partial class StaticYamlContext : StaticContext
{
    internal static StaticYamlContext Instance { get; } = new StaticYamlContext();
}
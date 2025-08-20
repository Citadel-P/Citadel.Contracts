using Hosting.DockerClient.ComposeParser;
using YamlDotNet.Serialization;

namespace Tests.Unit;

public class ComposeYamlParserTests
{
    public static readonly IDeserializer Deserializer = ComposeYaml.Deserializer;
    public static readonly ISerializer Serializer = ComposeYaml.Serializer;

    [Fact]
    public void Deserialize_FullComposeYaml_ShouldReturnAllObjects()
    {
        var yaml = @"
        services:
          web:
            image: nginx:latest
            environment:
              NODE_ENV: production
              DEBUG: true
            ports:
              - ""8080:80""
        networks:
          default:
            driver: bridge
        volumes:
          data:
            driver: local
        secrets:
          mysecret:
            file: ./mysecret.txt        
        ";

        var compose = Deserializer.Deserialize<ComposeFile>(yaml);

        Assert.NotNull(compose);
        Assert.Single(compose.Services);
        Assert.Single(compose.Networks);
        Assert.Single(compose.Volumes);
        Assert.Single(compose.Secrets);

        var service = compose.Services["web"];
        Assert.Equal("nginx:latest", service.Image);
        Assert.Equal("8080:80", service.Ports[0].Raw);
        Assert.Equal("tcp", service.Ports[0].Protocol);

        var environment = service.Environment;
        Assert.Contains("NODE_ENV", environment);
        Assert.Equal("production", environment["NODE_ENV"]);

        var secret = compose.Secrets["mysecret"];
        Assert.Equal("./mysecret.txt", secret.File);

        var network = compose.Networks["default"];
        Assert.Equal("bridge", network.Driver);

        var volume = compose.Volumes["data"];
        Assert.Equal("local", volume.Driver);
    }

    [Fact]
    public void Serialize_And_Deserialize_Service_ShouldBeEqual()
    {
        var compose = new ComposeFile
        {
            Services = new Dictionary<string, Service>
            {
                ["web"] = new Service
                {
                    Image = "nginx:latest",
                    Environment = new EnvVars
                    {
                        ["NODE_ENV"] = "production",
                        ["DEBUG"] = "true"
                    },
                    Ports =
                    [
                        new PortMapping
                        {
                            Raw = "8080:80",
                            Protocol = "tcp"
                        }
                    ]
                }
            }
        };

        var yaml = Serializer.Serialize(compose);
        var deserialized = Deserializer.Deserialize<ComposeFile>(yaml);

        Assert.NotNull(deserialized);
        Assert.True(deserialized.Services.ContainsKey("web"));
        Assert.Equal("nginx:latest", deserialized.Services["web"].Image);
        Assert.Equal("production", deserialized.Services["web"].Environment["NODE_ENV"]);
        Assert.Equal("8080:80", deserialized.Services["web"].Ports[0].Raw);
    }

    [Fact]
    public void Deserialize_EmptyYaml_ShouldReturnEmptyComposeFile()
    {
        var yaml = @"";
        var compose = Deserializer.Deserialize<ComposeFile>(yaml);

        Assert.Null(compose);
        Assert.Empty(compose?.Services ?? []);
        Assert.Empty(compose?.Networks ?? []);
        Assert.Empty(compose?.Volumes ?? []);
        Assert.Empty(compose?.Secrets ?? []);
    }

    [Fact]
    public void Serialize_And_Deserialize_Network_ShouldBeEqual()
    {
        var compose = new ComposeFile
        {
            Networks = new Dictionary<string, NetworkDefinition>
            {
                ["default"] = new NetworkDefinition { Driver = "bridge" }
            }
        };

        var yaml = Serializer.Serialize(compose);
        var deserialized = Deserializer.Deserialize<ComposeFile>(yaml);

        Assert.NotNull(deserialized);
        Assert.True(deserialized.Networks.ContainsKey("default"));
        Assert.Equal("bridge", deserialized.Networks["default"].Driver);
    }
}


using Hosting.DockerClient.Compose.Parser;
using YamlDotNet.Serialization;

namespace Tests.Unit.Compose;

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
            restart: on-failure
            entrypoint: [""/custom-entrypoint.sh"", ""--flag""]
            command: [""command-1"", ""app"", ""--debug""]
            networks:
              custom-network:
                ipv4_address: 192.168.1.100
            deploy:
              resources:
                limits:
                  cpus: ""0.5""
                  memory: ""512M""
                reservations:
                  cpus: ""0.25""
                  memory: ""256M""
          db:
            image: postgres:latest
            networks:
              custom-network:
                ipv4_address: 192.168.1.101

        networks:
          custom-network:
            driver: bridge
            ipam:
              config:
                - subnet: 192.168.1.0/24
        volumes:
          data:
            driver: local
        secrets:
          mysecret:
            file: ./mysecret.txt        
        ";

        var compose = Deserializer.Deserialize<ComposeFile>(yaml);

        Assert.NotNull(compose);
        Assert.Equal(2, compose.Services?.Count);
        Assert.Single(compose.Networks);
        Assert.Single(compose.Volumes);
        Assert.Single(compose.Secrets);

        var webService = compose.Services["web"];
        Assert.Equal("nginx:latest", webService.Image);
        Assert.Equal("8080:80", webService.Ports[0].Raw);
        Assert.Equal("tcp", webService.Ports[0].Protocol);

        var webServiceResources = webService.Deploy?.Resources;
        Assert.NotNull(webServiceResources);
        Assert.Equal("0.5", webServiceResources.Limits.Cpus);
        Assert.Equal("512M", webServiceResources.Limits.Memory);
        Assert.Equal("0.25", webServiceResources.Reservations.Cpus);
        Assert.Equal("256M", webServiceResources.Reservations.Memory);

        var webServiceNetworks = webService.Networks;
        Assert.NotNull(webServiceNetworks);
        Assert.True(webServiceNetworks.ContainsKey("custom-network"));
        Assert.Equal("192.168.1.100", webServiceNetworks["custom-network"].IPv4Address);

        var dbervice = compose.Services["db"];
        Assert.Equal("postgres:latest", dbervice.Image);
        
        var dbNetworks = dbervice.Networks;
        Assert.NotNull(dbNetworks);
        Assert.True(dbNetworks.ContainsKey("custom-network"));
        Assert.Equal("192.168.1.101", dbNetworks["custom-network"].IPv4Address);

        var environment = webService.Environment;
        Assert.Contains("NODE_ENV", environment);
        Assert.Equal("production", environment["NODE_ENV"]);

        var secret = compose.Secrets["mysecret"];
        Assert.Equal("./mysecret.txt", secret.File);

        var network = compose.Networks["custom-network"];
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


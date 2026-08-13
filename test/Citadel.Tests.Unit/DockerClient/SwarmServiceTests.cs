using System.Text.Json;
using System.Buffers.Binary;
using System.Text;
using Hosting.DockerClient;
using Hosting.DockerClient.Serializer;
using Hosting.DockerClient.Services;
using Hosting.DockerClient.Models.Swarm;
using Moq;

namespace Tests.Unit.DockerClient;

public sealed class SwarmServiceTests
{
    [Fact]
    public async Task ListNodesAsync_ShouldUseOneNodeAndOneTaskSnapshot()
    {
        const string nodesJson = """
            [
              {
                "ID":"node-1",
                "Version":{"Index":12},
                "CreatedAt":"2026-08-03T12:00:00Z",
                "UpdatedAt":"2026-08-03T12:01:00Z",
                "Spec":{"Role":"manager","Availability":"active","Labels":{"zone":"west"}},
                "Description":{"Hostname":"manager-1","Platform":{"OS":"linux","Architecture":"x86_64"},"Engine":{"EngineVersion":"28.0"}},
                "Status":{"State":"ready","Addr":"10.0.0.1"},
                "ManagerStatus":{"Leader":true,"Reachability":"reachable"}
              },
              {
                "ID":"node-2",
                "Spec":{"Role":"worker","Availability":"drain"},
                "Description":{"Hostname":"worker-1"},
                "Status":{"State":"down"}
              }
            ]
            """;
        const string tasksJson = """
            [
              {"ID":"task-1","NodeID":"node-1","Status":{"State":"running"}},
              {"ID":"task-2","NodeID":"node-1","Status":{"State":"failed"}},
              {"ID":"task-3","NodeID":"node-2","Status":{"State":"running"}}
            ]
            """;
        var nodes = JsonSerializer.Deserialize<ICollection<Node>>(nodesJson, SDKContext.JsonSerializerOptions)!;
        var tasks = JsonSerializer.Deserialize<ICollection<Task1>>(tasksJson, SDKContext.JsonSerializerOptions)!;
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.NodeList("{}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(nodes);
        dockerClient
            .Setup(client => client.TaskList(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(tasks);

        var result = await CreateService(dockerClient.Object)
            .ListNodesAsync(500, includeTaskCounts: true, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var mapped, out var error), error?.Message);
        Assert.Equal(2, mapped.Count);
        var manager = mapped[0];
        Assert.Equal("manager-1", manager.Hostname);
        Assert.Equal("Manager", manager.Role);
        Assert.True(manager.IsLeader);
        Assert.Equal("Reachable", manager.Reachability);
        Assert.Equal(1, manager.RunningTaskCount);
        Assert.Equal(2, manager.DesiredTaskCount);
        Assert.Equal("west", manager.Labels["zone"]);

        dockerClient.Verify(
            client => client.NodeList("{}", It.IsAny<CancellationToken>()),
            Times.Once);
        dockerClient.Verify(
            client => client.TaskList(
                It.Is<string>(filters => filters.Contains("desired-state", StringComparison.Ordinal)),
                It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task ListNodesAsync_ShouldNotReturnPartialSnapshot_WhenTaskListingFails()
    {
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.NodeList("{}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<Node>());
        dockerClient
            .Setup(client => client.TaskList(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("task snapshot failed"));

        var result = await CreateService(dockerClient.Object)
            .ListNodesAsync(500, includeTaskCounts: true, TestContext.Current.CancellationToken);

        Assert.True(result.IsFailure());
    }

    [Fact]
    public async Task ListNodesAsync_ShouldApplyTheRequestedBoundBeforeMappingAndSkipTaskCounts()
    {
        var nodes = Enumerable.Range(0, 12)
            .Select(index => new Node
            {
                ID = $"node-{index:D2}",
                Description = new NodeDescription { Hostname = $"worker-{index:D2}" }
            })
            .ToArray();
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.NodeList("{}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(nodes);

        var result = await CreateService(dockerClient.Object)
            .ListNodesAsync(5, includeTaskCounts: false, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var mapped, out var error), error?.Message);
        Assert.Equal(5, mapped.Count);
        Assert.Equal("node-00", mapped[0].Id);
        Assert.Equal("node-04", mapped[^1].Id);
        dockerClient.Verify(
            client => client.TaskList(It.IsAny<string>(), It.IsAny<CancellationToken>()),
            Times.Never);
    }

    [Fact]
    public async Task UpdateNodeAsync_ShouldPreserveRoleAndNameWhileUpdatingAvailabilityAndLabels()
    {
        NodeSpec? sent = null;
        var current = new Node
        {
            ID = "node-1",
            Spec = new NodeSpec
            {
                Name = "worker-1",
                Role = NodeSpecRole.Worker,
                Availability = NodeSpecAvailability.Active,
                Labels = new Dictionary<string, string> { ["zone"] = "old" }
            }
        };
        var dockerClient = new Mock<IDockerClient>();
        dockerClient.Setup(client => client.NodeInspect("node-1", It.IsAny<CancellationToken>())).ReturnsAsync(current);
        dockerClient
            .Setup(client => client.NodeUpdate("node-1", 8, It.IsAny<NodeSpec>(), It.IsAny<CancellationToken>()))
            .Callback<string, long, NodeSpec, CancellationToken>((_, _, spec, _) => sent = spec)
            .Returns(Task.CompletedTask);

        var result = await CreateService(dockerClient.Object).UpdateNodeAsync(
            new UpdateSwarmNodeCommand(
                "node-1", 8, "Drain", new Dictionary<string, string> { ["zone"] = "maintenance" }),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess());
        Assert.NotNull(sent);
        Assert.Equal("worker-1", sent.Name);
        Assert.Equal(NodeSpecRole.Worker, sent.Role);
        Assert.Equal(NodeSpecAvailability.Drain, sent.Availability);
        Assert.Equal("maintenance", sent.Labels["zone"]);
    }

    [Fact]
    public async Task InspectServiceAsync_ShouldReadLiveTaskCountsForTheService()
    {
        const string serviceJson = """
            {
              "ID":"service-1",
              "Spec":{"Name":"web","Mode":{"Replicated":{"Replicas":3}},"TaskTemplate":{"ContainerSpec":{"Image":"nginx:latest"}}}
            }
            """;
        const string tasksJson = """
            [
              {"ID":"task-1","ServiceID":"service-1","Status":{"State":"running"}},
              {"ID":"task-2","ServiceID":"service-1","Status":{"State":"preparing"}},
              {"ID":"task-3","ServiceID":"another-service","Status":{"State":"running"}}
            ]
            """;
        var service = JsonSerializer.Deserialize<Service>(serviceJson, SDKContext.JsonSerializerOptions)!;
        var tasks = JsonSerializer.Deserialize<ICollection<Task1>>(tasksJson, SDKContext.JsonSerializerOptions)!;
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ServiceInspect("service-1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(service);
        dockerClient
            .Setup(client => client.TaskList(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(tasks);

        var result = await CreateService(dockerClient.Object)
            .InspectServiceAsync("service-1", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var mapped, out var error), error?.Message);
        Assert.Equal("web", mapped.Name);
        Assert.Equal(1, mapped.RunningTaskCount);
        Assert.Equal(2, mapped.DesiredTaskCount);
        Assert.NotNull(mapped.Definition);
        Assert.Equal("nginx:latest", mapped.Definition.Image);
        Assert.Equal("Replicated", mapped.Definition.SchedulingMode);
        Assert.Equal(3, mapped.Definition.Replicas);
        dockerClient.Verify(client => client.TaskList(
            It.Is<string>(filters => filters.Contains("service-1", StringComparison.Ordinal)),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task InspectTaskAsync_ShouldIncludeTheRuntimeContainerId()
    {
        const string taskJson = """
            {
              "ID":"task-1",
              "NodeID":"node-1",
              "Status":{
                "State":"running",
                "ContainerStatus":{"ContainerID":"container-1","PID":42,"ExitCode":0}
              }
            }
            """;
        var task = JsonSerializer.Deserialize<Task1>(taskJson, SDKContext.JsonSerializerOptions)!;
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.TaskInspect("task-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(task);

        var result = await CreateService(dockerClient.Object)
            .InspectTaskAsync("task-1", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var mapped, out var error), error?.Message);
        Assert.Equal("container-1", mapped.ContainerId);
    }

    [Fact]
    public async Task ListSecretsAsync_ShouldReturnMetadataWithoutSecretData()
    {
        const string secretsJson = """
            [{"ID":"secret-1","Spec":{"Name":"db-password","Data":"c2VjcmV0","Labels":{"team":"ops"}}}]
            """;
        var secrets = JsonSerializer.Deserialize<ICollection<Secret>>(secretsJson, SDKContext.JsonSerializerOptions)!;
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.SecretList("{}", It.IsAny<CancellationToken>()))
            .ReturnsAsync(secrets);

        var result = await CreateService(dockerClient.Object)
            .ListSecretsAsync(500, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var mapped, out var error), error?.Message);
        var secret = Assert.Single(mapped);
        Assert.Equal("db-password", secret.Name);
        Assert.Equal("ops", secret.Labels["team"]);
        Assert.Null(typeof(Hosting.DockerClient.Models.Swarm.SwarmSecretResult).GetProperty("Data"));
    }

    [Fact]
    public async Task CreateSecretAsync_ShouldEncodeDataWithoutInspectingAfterMutation()
    {
        Body5? sent = null;
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.SecretCreate(It.IsAny<Body5>(), It.IsAny<CancellationToken>()))
            .Callback<Body5, CancellationToken>((body, _) => sent = body)
            .ReturnsAsync(new SwarmResourceCreateResponse { ID = "secret-created" });
        var result = await CreateService(dockerClient.Object).CreateSecretAsync(
            new CreateSwarmSecretCommand("database-password", "sensitive"u8.ToArray(), new Dictionary<string, string> { ["team"] = "ops" }),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess());
        Assert.NotNull(sent);
        Assert.Equal(Convert.ToBase64String("sensitive"u8), sent.Data);
        Assert.Equal("ops", sent.Labels["team"]);
        Assert.Null(typeof(Hosting.DockerClient.Models.Swarm.SwarmSecretResult).GetProperty("Data"));
        dockerClient.Verify(client => client.SecretInspect(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task UpdateSecretLabelsAsync_ShouldPreserveImmutableSpecAndUseRequestedVersion()
    {
        const string secretId = "secret-1";
        SecretSpec? sent = null;
        var current = new Secret
        {
            ID = secretId,
            Version = new ObjectVersion { Index = 7 },
            Spec = new SecretSpec
            {
                Name = "database-password",
                Driver = new Driver { Name = "vault" },
                Templating = new Driver { Name = "golang" },
                Labels = new Dictionary<string, string> { ["old"] = "value" }
            }
        };
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.SecretInspect(secretId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(current);
        dockerClient
            .Setup(client => client.SecretUpdate(secretId, 7, It.IsAny<SecretSpec>(), It.IsAny<CancellationToken>()))
            .Callback<string, long, SecretSpec, CancellationToken>((_, _, spec, _) => sent = spec)
            .Returns(Task.CompletedTask);

        var result = await CreateService(dockerClient.Object).UpdateSecretLabelsAsync(
            new UpdateSwarmSecretLabelsCommand(secretId, 7, new Dictionary<string, string> { ["team"] = "platform" }),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess());
        Assert.NotNull(sent);
        Assert.Equal(current.Spec.Name, sent.Name);
        Assert.Equal(current.Spec.Driver, sent.Driver);
        Assert.Equal(current.Spec.Templating, sent.Templating);
        Assert.Equal("platform", sent.Labels["team"]);
        dockerClient.Verify(client => client.SecretInspect(secretId, It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task CreateAndDeleteConfigAsync_ShouldSendDataOnceAndDeleteTheCreatedId()
    {
        Body6? sent = null;
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ConfigCreate(It.IsAny<Body6>(), It.IsAny<CancellationToken>()))
            .Callback<Body6, CancellationToken>((body, _) => sent = body)
            .ReturnsAsync(new SwarmResourceCreateResponse { ID = "config-created" });
        dockerClient
            .Setup(client => client.ConfigDelete("config-created", It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);

        var service = CreateService(dockerClient.Object);
        var created = await service.CreateConfigAsync(
            new CreateSwarmConfigCommand("application-config", "setting=true"u8.ToArray(), new Dictionary<string, string>()),
            TestContext.Current.CancellationToken);
        var deleted = await service.DeleteConfigAsync("config-created", TestContext.Current.CancellationToken);

        Assert.True(created.IsSuccess());
        Assert.NotNull(sent);
        Assert.Equal(Convert.ToBase64String("setting=true"u8), sent.Data);
        Assert.True(deleted.IsSuccess());
        dockerClient.Verify(client => client.ConfigInspect(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
        dockerClient.Verify(client => client.ConfigDelete("config-created", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetConfigDataAsync_ShouldDecodeTheInspectedConfigPayload()
    {
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ConfigInspect("config-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Config
            {
                ID = "config-1",
                Spec = new ConfigSpec { Data = Convert.ToBase64String("setting=true\n"u8) }
            });

        var result = await CreateService(dockerClient.Object)
            .GetConfigDataAsync("config-1", TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var data, out var error), error?.Message);
        Assert.Equal("setting=true\n", Encoding.UTF8.GetString(data));
        dockerClient.Verify(
            client => client.ConfigInspect("config-1", It.IsAny<CancellationToken>()),
            Times.Once);
    }

    [Fact]
    public async Task CreateServiceAsync_ShouldSendCompleteTypedSpecAndReturnWarnings()
    {
        Body3? sent = null;
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ServiceCreate(
                It.IsAny<Body3>(),
                "registry-auth",
                It.IsAny<CancellationToken>()))
            .Callback<Body3, string, CancellationToken>((body, _, _) => sent = body)
            .ReturnsAsync(new ServiceCreateResponse
            {
                ID = "service-created",
                Warnings = ["worker is temporarily unavailable"]
            });

        var result = await CreateService(dockerClient.Object).CreateServiceAsync(
            new CreateSwarmServiceCommand(
                Guid.CreateVersion7(),
                "managed-web",
                CreateMutationSpec(),
                new Dictionary<string, string>
                {
                    ["com.citadel.managed"] = "true",
                    ["com.citadel.operation-id"] = "operation"
                },
                "registry-auth"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var created, out var error), error?.Message);
        Assert.Equal("service-created", created.ServiceId);
        Assert.Equal("worker is temporarily unavailable", Assert.Single(created.Warnings));
        Assert.NotNull(sent);
        Assert.Equal("managed-web", sent.Name);
        Assert.Equal("registry.example/nginx@sha256:applied", sent.TaskTemplate.ContainerSpec.Image);
        Assert.Equal(2L, sent.Mode.Replicated.Replicas);
        Assert.Equal("network-1", Assert.Single(sent.TaskTemplate.Networks).Target);
        var secretFile = Assert.Single(sent.TaskTemplate.ContainerSpec.Secrets).File;
        Assert.Equal("/run/secrets/secret", secretFile.Name);
        Assert.Equal("0", secretFile.UID);
        Assert.Equal("0", secretFile.GID);
        Assert.Equal(292, secretFile.Mode);
        var configFile = Assert.Single(sent.TaskTemplate.ContainerSpec.Configs).File;
        Assert.Equal("/etc/config", configFile.Name);
        Assert.Equal("0", configFile.UID);
        Assert.Equal("0", configFile.GID);
        Assert.Equal(292, configFile.Mode);
        Assert.Equal("true", sent.Labels["com.citadel.managed"]);
    }

    [Fact]
    public async Task UpdateServiceAsync_ShouldReplaceManagedLabelsAndPreserveUnsupportedFields()
    {
        Body4? sent = null;
        var rollback = new RollbackConfig { Parallelism = 3 };
        var logDriver = new LogDriver
        {
            Name = "syslog",
            Options = new Dictionary<string, string> { ["tag"] = "preserve-me" }
        };
        var current = new Service
        {
            Spec = new ServiceSpec
            {
                Name = "runtime-name",
                Labels = new Dictionary<string, string>
                {
                    ["custom"] = "preserved",
                    ["com.citadel.operation-id"] = "old-operation"
                },
                TaskTemplate = new TaskSpec
                {
                    ContainerSpec = new ContainerSpec { Image = "old-image" },
                    ForceUpdate = 4,
                    LogDriver = logDriver
                },
                Mode = new Mode { Replicated = new Replicated { Replicas = 1 } },
                RollbackConfig = rollback
            }
        };
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ServiceInspect("service-1", false, It.IsAny<CancellationToken>()))
            .ReturnsAsync(current);
        dockerClient
            .Setup(client => client.ServiceUpdate(
                "service-1",
                7,
                RegistryAuthFrom.Spec,
                string.Empty,
                It.IsAny<Body4>(),
                "registry-auth",
                It.IsAny<CancellationToken>()))
            .Callback<string, int, RegistryAuthFrom?, string, Body4, string, CancellationToken>(
                (_, _, _, _, body, _, _) => sent = body)
            .ReturnsAsync(new ServiceUpdateResponse { Warnings = [] });

        var result = await CreateService(dockerClient.Object).UpdateServiceAsync(
            new UpdateSwarmServiceCommand(
                Guid.CreateVersion7(),
                "service-1",
                7,
                CreateMutationSpec(forceUpdate: 1),
                new Dictionary<string, string>
                {
                    ["custom"] = "configured",
                    ["com.citadel.managed"] = "true",
                    ["com.citadel.operation-id"] = "new-operation"
                },
                "registry-auth"),
            TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out _, out var error), error?.Message);
        Assert.NotNull(sent);
        Assert.Same(rollback, sent.RollbackConfig);
        Assert.Same(logDriver, sent.TaskTemplate.LogDriver);
        Assert.Equal("configured", sent.Labels["custom"]);
        Assert.Equal("new-operation", sent.Labels["com.citadel.operation-id"]);
        Assert.Equal(5, sent.TaskTemplate.ForceUpdate);
        Assert.Equal("registry.example/nginx@sha256:applied", sent.TaskTemplate.ContainerSpec.Image);
        dockerClient.Verify(client => client.ServiceUpdate(
            "service-1", 7, RegistryAuthFrom.Spec, string.Empty,
            It.IsAny<Body4>(), "registry-auth", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task GetServiceLogsAsync_ShouldClampTailAndDisposeStream()
    {
        var stream = new MemoryStream("first\nsecond\n"u8.ToArray());
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ServiceLogs(
                "service-1", true, false, true, true, 0, true, "200",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(stream);

        var result = await CreateService(dockerClient.Object)
            .GetServiceLogsAsync("service-1", 500, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var logs, out var error), error?.Message);
        Assert.Equal(["first", "second"], logs.Lines);
        Assert.False(logs.Truncated);
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task GetTaskLogsAsync_ShouldUseTaskEndpointAndPropagateCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.TaskLogs(
                "task-1", false, false, true, true, 0, true, "10",
                cancellation.Token))
            .ThrowsAsync(new OperationCanceledException(cancellation.Token));

        cancellation.Cancel();

        await Assert.ThrowsAsync<OperationCanceledException>(() => CreateService(dockerClient.Object)
            .GetTaskLogsAsync("task-1", 10, cancellation.Token));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetServiceLogsAsync_ShouldBoundOversizedRawAndFramedPayloads(bool framed)
    {
        const int maximumBytes = 1024 * 1024;
        var payload = Enumerable.Repeat((byte)'x', maximumBytes + 4096).ToArray();
        var body = framed ? Frame(payload) : payload;
        var stream = new MemoryStream(body);
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ServiceLogs(
                "service-1", true, false, true, true, 0, true, "200",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(stream);

        var result = await CreateService(dockerClient.Object)
            .GetServiceLogsAsync("service-1", 200, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var logs, out var error), error?.Message);
        Assert.True(logs.Truncated);
        Assert.Equal(maximumBytes, Assert.Single(logs.Lines).Length);
        Assert.False(stream.CanRead);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GetServiceLogsAsync_ShouldReportTruncatedWhitespacePayloads(bool framed)
    {
        const int maximumBytes = 1024 * 1024;
        var payload = Enumerable.Repeat((byte)' ', maximumBytes + 1).ToArray();
        var stream = new MemoryStream(framed ? Frame(payload) : payload);
        var dockerClient = new Mock<IDockerClient>();
        dockerClient
            .Setup(client => client.ServiceLogs(
                "service-1", true, false, true, true, 0, true, "200",
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(stream);

        var result = await CreateService(dockerClient.Object)
            .GetServiceLogsAsync("service-1", 200, TestContext.Current.CancellationToken);

        Assert.True(result.IsSuccess(out var logs, out var error), error?.Message);
        Assert.Empty(logs.Lines);
        Assert.True(logs.Truncated);
        Assert.False(stream.CanRead);
    }

    [Fact]
    public async Task ReadStreamForBytesAsync_ShouldCountEmptyLinesTowardRawInputLimit()
    {
        var stream = new MemoryStream("\n\n\n\nhidden\n"u8.ToArray());
        var read = await new StreamService().ReadStreamForBytesAsync(
            Task.FromResult<Stream>(stream),
            4,
            TestContext.Current.CancellationToken);

        Assert.Empty(read.Chunks);
        Assert.True(read.Truncated);
        Assert.False(stream.CanRead);
    }

    private static byte[] Frame(byte[] payload)
    {
        var framed = new byte[payload.Length + 8];
        framed[0] = 1;
        BinaryPrimitives.WriteInt32BigEndian(framed.AsSpan(4, 4), payload.Length);
        payload.CopyTo(framed, 8);
        return framed;
    }

    private static SwarmServiceMutationSpec CreateMutationSpec(int forceUpdate = 0) => new(
        "registry.example/nginx@sha256:applied",
        "Replicated",
        2,
        ["nginx"],
        ["-g", "daemon off;"],
        ["APP_ENV=test"],
        "101",
        "/srv/app",
        new SwarmHealthCheckSpec(["CMD", "true"], 30_000_000_000, 5_000_000_000, 3, 1_000_000_000),
        10_000_000_000,
        [new SwarmPortSpec(80, 8080, "tcp", "Ingress")],
        ["network-1"],
        [new SwarmMountSpec("Volume", "data", "/data", false)],
        [new SwarmSecretReferenceSpec("secret-1", "secret", "/run/secrets/secret")],
        [new SwarmConfigReferenceSpec("config-1", "config", "/etc/config")],
        new SwarmResourceSpec(1_000_000_000, 512 * 1024 * 1024, 500_000_000, 128 * 1024 * 1024),
        ["node.role==worker"],
        new SwarmRestartPolicySpec("OnFailure", 5_000_000_000, 3, 60_000_000_000),
        new SwarmUpdatePolicySpec(2, 2_000_000_000, "StartFirst", "Pause"),
        forceUpdate);

    private static SwarmService CreateService(IDockerClient dockerClient) =>
        new(dockerClient, new StreamService());
}

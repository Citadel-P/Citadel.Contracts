using System.Net;
using System.Text;
using System.Text.Json;
using Hosting.DockerClient;
using Hosting.DockerClient.Serializer;
using Refit;

namespace Tests.Unit.DockerClient;

public sealed class SwarmSerializationTests
{
    [Fact]
    public void DockerSerializer_ShouldDeserializeSwarmInspectResponse()
    {
        const string json = """
            {
              "ID": "cluster-id",
              "CreatedAt": "2026-08-03T12:00:00Z",
              "Version": { "Index": 7 },
              "JoinTokens": {
                "Worker": "worker-token",
                "Manager": "manager-token"
              }
            }
            """;

        var swarm = JsonSerializer.Deserialize<Swarm>(json, SDKContext.JsonSerializerOptions);

        Assert.NotNull(swarm);
        Assert.Equal("cluster-id", swarm.ID);
        Assert.Equal("2026-08-03T12:00:00Z", swarm.CreatedAt);
        Assert.Equal((ulong?)7, swarm.Version.Index);
        Assert.Equal("worker-token", swarm.JoinTokens.Worker);
        Assert.Equal("manager-token", swarm.JoinTokens.Manager);
    }

    [Fact]
    public void DockerSerializer_ShouldDeserializeSwarmInventoryLists()
    {
        const string servicesJson = """[{"ID":"service-1"}]""";
        const string tasksJson = """[{"ID":"task-1"}]""";

        var services = JsonSerializer.Deserialize<ICollection<Service>>(servicesJson, SDKContext.JsonSerializerOptions);
        var tasks = JsonSerializer.Deserialize<ICollection<Task1>>(tasksJson, SDKContext.JsonSerializerOptions);

        Assert.Equal("service-1", Assert.Single(services!).ID);
        Assert.Equal("task-1", Assert.Single(tasks!).ID);
    }

    [Fact]
    public void DockerSerializer_ShouldDeserializeSwarmNodes()
    {
        const string nodesJson = """[{"ID":"node-1","Description":{"Hostname":"worker-1"}}]""";

        var nodes = JsonSerializer.Deserialize<ICollection<Node>>(nodesJson, SDKContext.JsonSerializerOptions);

        var node = Assert.Single(nodes!);
        Assert.Equal("node-1", node.ID);
        Assert.Equal("worker-1", node.Description.Hostname);
    }

    [Fact]
    public async Task DockerClient_ShouldReadSwarmLogsAsStreamWithoutJsonMetadata()
    {
        using var httpClient = new HttpClient(new StaticResponseHandler("service output\n"))
        {
            BaseAddress = new Uri("http://localhost")
        };
        var client = RestService.ForGenerated<IDockerClient>(
            httpClient,
            new RefitSettings { ContentSerializer = new STJSourceGeneratorSerializer() });

        await using var stream = await client.ServiceLogs(
            "service-1", false, false, true, true, 0, true, "100",
            TestContext.Current.CancellationToken);
        using var reader = new StreamReader(stream);

        Assert.Equal("service output\n", await reader.ReadToEndAsync(TestContext.Current.CancellationToken));
    }

    private sealed class StaticResponseHandler(string content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                RequestMessage = request,
                Content = new ByteArrayContent(Encoding.UTF8.GetBytes(content))
            });
    }
}

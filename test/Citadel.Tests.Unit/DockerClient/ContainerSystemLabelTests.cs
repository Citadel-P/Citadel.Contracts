using Hosting.DockerClient;
using Hosting.DockerClient.Mappers;

namespace Tests.Unit.DockerClient;

public class ContainerSystemLabelTests
{
    [Theory]
    [InlineData("true", "core", true, "core")]
    [InlineData("TRUE", "database", true, "database")]
    [InlineData("false", "core", false, null)]
    public void Map_UsesExplicitSystemLabels(
        string systemValue,
        string role,
        bool expectedSystem,
        string? expectedRole)
    {
        var summary = CreateSummary(new Dictionary<string, string>
        {
            ["com.citadel.system"] = systemValue,
            ["com.citadel.system-role"] = role
        });

        var result = summary.Map();

        Assert.Equal(expectedSystem, result.IsSystem);
        Assert.Equal(expectedRole, result.SystemRole);
    }

    [Fact]
    public void Map_IgnoresRoleWithoutSystemMarker()
    {
        var result = CreateSummary(new Dictionary<string, string>
        {
            ["com.citadel.system-role"] = "core"
        }).Map();

        Assert.False(result.IsSystem);
        Assert.Null(result.SystemRole);
    }

    [Theory]
    [InlineData("com.citadel.managed", true)]
    [InlineData("COM.CITADEL.STACK-ID", true)]
    [InlineData("x-citadel.release-id", true)]
    [InlineData("com.docker.compose.project", false)]
    public void Map_ReportsReservedCitadelLabels(string label, bool expected)
    {
        var result = CreateSummary(new Dictionary<string, string>
        {
            [label] = "value"
        }).Map();

        Assert.Equal(expected, result.HasCitadelOwnershipLabels);
    }

    [Fact]
    public void Map_IdentifiesSwarmTaskContainers()
    {
        var result = CreateSummary(new Dictionary<string, string>
        {
            ["com.docker.swarm.task.id"] = "task-id",
            ["com.docker.stack.namespace"] = "redis-test"
        }).Map();

        Assert.True(result.IsSwarmTask);
        Assert.Equal("redis-test", result.Stack);
        Assert.False(result.HasCitadelOwnershipLabels);
    }

    [Fact]
    public void Map_DoesNotTreatAStackNamespaceLabelOnARegularContainerAsAStack()
    {
        var result = CreateSummary(new Dictionary<string, string>
        {
            ["com.docker.stack.namespace"] = "redis-test"
        }).Map();

        Assert.False(result.IsSwarmTask);
        Assert.Null(result.Stack);
    }

    private static ContainerSummary CreateSummary(IDictionary<string, string> labels)
        => new()
        {
            Id = "container-id",
            Names = ["/container"],
            Labels = labels
        };
}

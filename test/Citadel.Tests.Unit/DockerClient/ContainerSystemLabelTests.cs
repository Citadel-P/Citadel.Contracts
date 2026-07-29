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

    private static ContainerSummary CreateSummary(IDictionary<string, string> labels)
        => new()
        {
            Id = "container-id",
            Names = ["/container"],
            Labels = labels
        };
}

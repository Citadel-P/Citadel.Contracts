namespace Hosting.DockerClient.Models.Networks;

public sealed record ListNetworksCommand(
    string? Id = null,
    string? Name = null,
    bool? Dangling = null,
    string? Driver = null);

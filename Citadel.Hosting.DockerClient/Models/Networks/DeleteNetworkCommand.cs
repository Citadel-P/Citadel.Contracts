namespace Hosting.DockerClient.Models.Networks;

public record DeleteNetworkCommand(IReadOnlyList<string> Ids);

public record DeleteNetworkResult();
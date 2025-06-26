namespace Hosting.DockerClient.Models.Containers;

public sealed record DeleteContainersCommand(
        string[] ContainersIds,
        bool? V = false,
        bool? Force = false,
        bool? Link = false);
namespace Hosting.DockerClient.Models.Containers;

public sealed record ListContainersCommand(
        bool? All = false,
        int? Limit = null,
        bool? Size = null,
        IDictionary<string, IDictionary<string, bool>>? Filters = null);

namespace Hosting.DockerClient.Models.Images;

public sealed record DeleteImageCommand(string[] Ids, bool Force = false, bool NoPrune = false);
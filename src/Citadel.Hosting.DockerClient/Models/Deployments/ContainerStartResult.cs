namespace Hosting.DockerClient.Models.Deployments;

public sealed record ApplyDeploymentResult(string ContainerId, DeployedContainerState DeployedContainerState);
public enum DeployedContainerState
{
    Running,
    Exited,
    Timeout
}

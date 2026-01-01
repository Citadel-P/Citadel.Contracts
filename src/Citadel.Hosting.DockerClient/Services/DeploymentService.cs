using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Models.Deployments;
using LightResults;
using Refit;

namespace Hosting.DockerClient.Services;

public interface IDeploymentService
{
    Task<Result<ApplyDeploymentResult>> ApplyDeploymentAsync(ApplyDeploymentSpec spec, CancellationToken cancellationToken);
}

internal class DeploymentService(IDockerClient dockerClient) : IDeploymentService
{
    public async Task<Result<ApplyDeploymentResult>> ApplyDeploymentAsync(ApplyDeploymentSpec spec, CancellationToken cancellationToken)
    {
        try
        {
            var body = spec.MapToRequestBody();
            var container = await dockerClient.ContainerCreate(name: spec.Name, platform: string.Empty, body: body, cancellationToken);
            await dockerClient.ContainerStart(container.Id, "_", cancellationToken);

            var inspectResult = await dockerClient.ContainerInspect(container.Id, true, cancellationToken);

            // Check if the container has a health check configured
            if (inspectResult.State.Health is not null)
            {
                var healthResponse = await WaitForHealthAsync(container.Id, TimeSpan.FromSeconds(30), cancellationToken);
                return new ApplyDeploymentResult(ContainerId: container.Id, DeployedContainerState: healthResponse);
            }
            // Fallback
            else 
            {
                var healthResponse = await WaitForContainerStartAsync(container.Id, TimeSpan.FromSeconds(30), cancellationToken);
                return new ApplyDeploymentResult(ContainerId: container.Id, DeployedContainerState: healthResponse);
            }
        }
        catch (ApiException ex)
        {
            return ex.ToError<ApplyDeploymentResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<ApplyDeploymentResult>(ex.Message);
        }
    }

    async Task<DeployedContainerState> WaitForHealthAsync(string containerId, TimeSpan timeout, CancellationToken ct)
    {
        var start = DateTime.UtcNow;

        while (DateTime.UtcNow - start < timeout)
        {
            var inspect = await dockerClient.ContainerInspect(containerId, true, ct);

            if (inspect.State.Health.Status != HealthStatus.Starting)
                return inspect.State.Health.Status == HealthStatus.Healthy ? DeployedContainerState.Running : DeployedContainerState.Exited;


            await Task.Delay(500, ct);
        }

        return DeployedContainerState.Timeout;
    }

    async Task<DeployedContainerState> WaitForContainerStartAsync(string containerId, TimeSpan timeout, CancellationToken ct)
    {
        await Task.Delay(1000, ct);
        var start = DateTime.UtcNow;

        while (DateTime.UtcNow - start < timeout)
        {
            var inspect = await dockerClient.ContainerInspect(containerId, true, ct);

            if (inspect.State.Running == true)
                return DeployedContainerState.Running;

            if (inspect.State.Status is ContainerStateStatus.Exited or ContainerStateStatus.Dead)
                return DeployedContainerState.Exited;

            await Task.Delay(500, ct);
        }

        return DeployedContainerState.Timeout;
    }
}

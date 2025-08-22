using System.Runtime.CompilerServices;
using Hosting.DockerClient.Compose.Parser;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Images;
using Hosting.DockerClient.Models.Networks;
using Hosting.DockerClient.Models.Volumes;
using Hosting.DockerClient.Services;

namespace Hosting.DockerClient.Compose.Planner;

public interface IDeploymentPlanner
{
    /// <summary>
    /// Deploys the compose file and yields progress events.
    /// </summary>
    /// <remarks>
    /// The current implementation is sequential. We can add a parallel mode where independent services (from the topo sort) are deployed concurrently
    /// </remarks>
    IAsyncEnumerable<DeploymentEvent> DeployAsync(ComposeFile compose, PullImageStreamCommand pullImageCommand, CancellationToken cancellationToken = default);
}

internal sealed class DeploymentPlanner(IContainerService containerService, IImageService imageService, INetworkService networkService, IVolumeService volumeService) : IDeploymentPlanner
{
    public async IAsyncEnumerable<DeploymentEvent> DeployAsync(ComposeFile compose, PullImageStreamCommand pullImageCommand, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(compose);

        // 1. Ensure top-level networks
        if (compose.Networks != null)
        {
            var listResult = await networkService.ListAsync(new ListNetworksCommand(), cancellationToken);
            if (!listResult.IsSuccess(out var networkList, out var error))
            {
                yield return new StepFailedEvent("list networks", $"Failed to list networks: {error}");
                yield break;
            }

            foreach (var kv in compose.Networks)
            {
                var name = kv.Key;
                var def = kv.Value;
                await foreach (var ev in EnsureNetworkAsync(name, def, networkList, cancellationToken))
                    yield return ev;
            }
        }

        // 2. Ensure top-level volumes
        if (compose.Volumes != null)
        {
            var listResult = await volumeService.ListAsync(new ListVolumesCommand(null, null, null), cancellationToken);
            if (!listResult.IsSuccess(out var volumesResult, out var error))
            {
                yield return new StepFailedEvent("list volumes", $"Failed to list volumes: {error}");
                yield break;
            }

            foreach (var kv in compose.Volumes)
            {
                var name = kv.Key;
                var def = kv.Value;
                await foreach (var ev in EnsureVolumeAsync(name, def, volumesResult.Volumes, cancellationToken))
                    yield return ev;
            }
        }

        // 3. Compute service order (topological based on depends_on)
        var services = compose.Services ?? [];
        var order = TopologicalSortServices(services);

        // 4. Deploy each service in order
        foreach (var svcName in order)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var svc = services[svcName];
            var stepPrefix = $"service:{svcName}";

            // If service uses build, we currently require a pre-built image.
            if (svc.Build != null)
            {
                yield return new StepProgressEvent(stepPrefix + ":build", $"Service '{svcName}' has a build section. Build is not handled by planner. Ensure image is built.");
                // Optionally we could call out to a build service here.
            }

            var image = svc.Image;
            if (string.IsNullOrEmpty(image))
            {
                yield return new StepFailedEvent(stepPrefix + ":image", $"Service '{svcName}' does not have an image; unsupported by planner.");
                continue;
            }

            // 4a. Pull image (idempotent: if image exists skip, but we still may re-pull if requested)
            await foreach (var ev in PullImageStepAsync(pullImageCommand, stepPrefix + ":pull", image, cancellationToken))
                yield return ev;

            // 4b. Create container
            var containerId = string.Empty;
            await foreach (var ev in CreateContainerStepAsync(stepPrefix + ":create", svcName, svc, cancellationToken))
            {
                yield return ev;
                if (ev is StepCompletedEvent completed && !string.IsNullOrEmpty(completed.ResourceId))
                    containerId = completed.ResourceId;
            }

            // 4c. Start container
            await foreach (var ev in StartContainerStepAsync(stepPrefix + ":start", svcName, containerId, svc, cancellationToken))
                yield return ev;

            // 4d. Optionally wait for healthcheck if defined
            if (svc.Healthcheck != null)
            {
                await foreach (var ev in WaitForHealthyAsync(stepPrefix + ":health", svcName, containerId, TimeSpan.FromMinutes(2), cancellationToken))
                    yield return ev;
            }
        }

        yield return new StepCompletedEvent("deploy:all", "Compose deployment finished.");
    }

    #region Steps (Ensure network/volume, pull, create, start, wait for health)

    private async IAsyncEnumerable<DeploymentEvent> EnsureNetworkAsync(string name, NetworkDefinition def, IEnumerable<NetworkResult> networkList, [EnumeratorCancellation] CancellationToken ct)
    {
        var stepId = $"network:{name}:create";
        yield return new StepStartedEvent(stepId, $"Ensure network '{name}'");

        var networks = networkList ?? [];
        if (networks.Any(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            yield return new StepProgressEvent(stepId, "Network already exists - skipping");
            yield return new StepCompletedEvent(stepId, "Network exists");
            yield break;
        }

        // Create network
        yield return new StepProgressEvent(stepId, "Creating network...");
        var createCmd = new CreateNetworkCommand
        (
            Name: def?.Name ?? name,
            Driver: def?.Driver,
            Scope: null,
            Internal: def?.Internal ?? false,
            Attachable: def?.Attachable ?? false,
            Ingress: null,
            ConfigOnly: null,
            EnableIPv4: null,
            EnableIPv6: null,
            Ipam: def?.Ipam is null ? null : new Hosting.DockerClient.IPAM
            {
                Driver = def.Ipam.Driver,
                Config = def.Ipam.Config?.Select(c => new Hosting.DockerClient.IPAMConfig
                {
                    Gateway = c.Gateway,
                    IPRange = c.IpRange,
                    Subnet = c.Subnet,
                    AuxiliaryAddresses = c.AuxAddresses
                }).ToList()
            },
            ConfigFrom: null,
            Options: def?.DriverOpts ?? [],
            Labels: def?.Labels ?? []
        );

        var createRes = await networkService.CreateAsync(createCmd, ct);
        if (!createRes.IsSuccess(out var networkResult, out var createNetworkError))
        {
            yield return new StepFailedEvent(stepId, $"Network creation failed: {createNetworkError}");
            yield break;
        }

        yield return new StepCompletedEvent(stepId, $"Network created Id = {networkResult.Id}");
    }

    private async IAsyncEnumerable<DeploymentEvent> EnsureVolumeAsync(string name, VolumeDefinition def, IEnumerable<VolumeResult> volumes, [EnumeratorCancellation] CancellationToken ct)
    {
        var stepId = $"volume:{name}";
        yield return new StepStartedEvent(stepId, $"Ensure volume '{name}'");

        var existing = volumes.FirstOrDefault(v => string.Equals(v.Name, name, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            yield return new StepProgressEvent(stepId, "Volume already exists - skipping");
            yield return new StepCompletedEvent(stepId, "Volume exists");
            yield break;
        }

        var createCmd = new CreateVolumeCommand
        (
            Name: def?.Name ?? name,
            Driver: def?.Driver,
            DriverOpts: def?.DriverOpts ?? [],
            Labels: def?.Labels ?? []
        );

        var createRes = await volumeService.CreateAsync(createCmd, ct);
        if (!createRes.IsSuccess(out var volume, out var volumeFailed))
        {
            yield return new StepFailedEvent(stepId, $"Volume creation failed: {volumeFailed}");
            yield break;
        }

        yield return new StepCompletedEvent(stepId, $"Volume created, name = {volume.Name}");
    }

    private async IAsyncEnumerable<DeploymentEvent> PullImageStepAsync(PullImageStreamCommand pullImageCommand, string stepId, string imageName, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new StepStartedEvent(stepId, $"Pull image '{imageName}'");

        // Quick existence check (inspect by name) to avoid unnecessary pull
        var inspectRes = await imageService.InspectAsync(imageName, ct);
        if (inspectRes.IsSuccess())
        {
            yield return new StepProgressEvent(stepId, "Image already present - skipping pull");
            yield break;
        }

        // Stream the docker pull progress and map JSONMessage => PullProgressEvent
        await foreach (var msg in imageService.StreamPullImage(pullImageCommand, ct))
        {
            if (msg.Error is not null)
            {
                yield return new StepFailedEvent(stepId, $"Pull error, code = {msg.Error.Code}, message = {msg.Error?.Message}");
                yield break;
            }

            yield return new PullProgressEvent(stepId, imageName, msg.ID, msg.Status, msg.ProgressMessage, 
                new ImagePullProgress(Units: msg.Progress.Units, Current: msg.Progress.Current, Total: msg.Progress.Total, Start: msg.Progress.Start));
        }

        yield return new StepCompletedEvent(stepId, "Image pulled");
    }

    private async IAsyncEnumerable<DeploymentEvent> CreateContainerStepAsync(string stepId, string serviceName, Parser.Service svc, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new StepStartedEvent(stepId, $"Create container for service '{serviceName}'");

        _ = long.TryParse(svc.Deploy?.Resources?.Limits?.Cpus, out long cpuLimit);
        var createCmd = new CreateContainersCommand
        (
            ImageId: svc.Image ?? "",
            Name: svc.ContainerName ?? $"{serviceName}_1",
            WorkingDir: svc.WorkingDir,
            User: svc.User,
            MemoryLimit: ToBytes(svc.Deploy?.Resources?.Limits?.Memory),
            CpuQuota: cpuLimit,
            MemoryReservation: ToBytes(svc.Deploy?.Resources?.Reservations?.Memory),
            AutoRemove: null,
            RestartPolicy: MapRestartPolicy(svc.RestartPolicyLegacy),
            Labels: svc.Labels,
            EnvVars: svc.Environment?.Select(kv => kv.Key +"="+ kv.Value).ToList(),
            Ports: svc.Ports?.Select(p => p.Raw)?.ToList(),
            Volumes: svc.Volumes?.Select(v => v.Raw)?.ToList(),
            Networks: svc.Networks?.Map(),
            EntryPoint: svc.Entrypoint?.ToList(),
            Command: svc.Command?.ToList()
        );

        var createResult = await containerService.CreateAsync(createCmd, ct);
        if (!createResult.IsSuccess(out var createdContainerId, out var error))
        {
            yield return new StepFailedEvent(stepId, $"Create container failed: {error}");
            yield break;
        }

        yield return new StepProgressEvent(stepId, $"Container created: {createdContainerId}");
        yield return new StepCompletedEvent(stepId, ResourceId: createdContainerId);
    }

    private async IAsyncEnumerable<DeploymentEvent> StartContainerStepAsync(string stepId, string serviceName, string containerId, Parser.Service svc, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new StepStartedEvent(stepId, $"Start container {containerId} for service '{serviceName}'");

        var patchCmd = new PatchContainersCommand
        (
            ContainerIds: [containerId],
            Action: ContainerAction.START
        );

        var patchRes = await containerService.PatchAsync(patchCmd, ct);
        if (patchRes.IsFailure(out var error))
        {
            yield return new StepFailedEvent(stepId, $"Failed to start container: {error.Message}");
            yield break;
        }

        yield return new StepCompletedEvent(stepId, "Container started");
    }

    private async IAsyncEnumerable<DeploymentEvent> WaitForHealthyAsync(string stepId, string serviceName, string containerId, TimeSpan timeout, [EnumeratorCancellation] CancellationToken ct)
    {
        yield return new StepStartedEvent(stepId, $"Waiting for service '{serviceName}' health check");

        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();

            var inspectRes = await containerService.InspectAsync(containerId, ct);
            if (inspectRes.IsSuccess(out var inspect))
            {
                if (inspect.State.Health.Status == HealthStatus.Healthy)
                {
                    yield return new StepCompletedEvent(stepId, "Service healthy");
                    yield break;
                }

                yield return new StepProgressEvent(stepId, $"Current container status: {inspect.State.Status}, health: {inspect.State.Health.Status}");
            }

            await Task.Delay(TimeSpan.FromSeconds(3), ct);
        }

        yield return new StepFailedEvent(stepId, "Health check timeout");
    }

    #endregion

    #region Helpers & topo-sort

    private static string[] TopologicalSortServices(Dictionary<string, Compose.Parser.Service> services)
    {
        // Kahn's algorithm. If cycles exist, we break them arbitrarily (warning logged to progress).
        var names = services.Keys.ToList();
        var incoming = names.ToDictionary(n => n, _ => 0);
        var adjacency = names.ToDictionary(n => n, _ => new List<string>());

        foreach (var kv in services)
        {
            var src = kv.Key;
            var svc = kv.Value;
            if (svc.DependsOn != null)
            {
                foreach (var dep in svc.DependsOn.Keys)
                {
                    if (!services.ContainsKey(dep)) continue;
                    adjacency[dep].Add(src);
                    incoming[src]++;
                }
            }
        }

        var queue = new Queue<string>(incoming.Where(kv => kv.Value == 0).Select(kv => kv.Key));
        var result = new List<string>();

        while (queue.Count > 0)
        {
            var n = queue.Dequeue();
            result.Add(n);
            foreach (var m in adjacency[n])
            {
                incoming[m]--;
                if (incoming[m] == 0) queue.Enqueue(m);
            }
        }

        // remaining nodes are cycles — append them
        var remaining = names.Except(result).ToList();
        if (remaining.Count > 0)
        {
            result.AddRange(remaining);
        }

        return [.. result];
    }

    private static long ToBytes(string? val)
    {
        if (string.IsNullOrEmpty(val))
            return 0;
        if (val.EndsWith("M", StringComparison.OrdinalIgnoreCase))
            return long.Parse(val.Substring(0, val.Length - 1)) * 1024 * 1024; // MB
        else if (val.EndsWith("G", StringComparison.OrdinalIgnoreCase))
            return long.Parse(val.Substring(0, val.Length - 1)) * 1024 * 1024 * 1024; // GB
        else if (val.EndsWith("K", StringComparison.OrdinalIgnoreCase))
            return long.Parse(val.Substring(0, val.Length - 1)) * 1024; // KB
        else if (val.EndsWith("B", StringComparison.OrdinalIgnoreCase))
            return long.Parse(val.Substring(0, val.Length - 1)); // Bytes
        else
            return long.Parse(val); // assume bytes if no suffix
    }

    private static RestartPolicyName MapRestartPolicy(string? restartPolicy)
    {
        if (string.IsNullOrEmpty(restartPolicy))
            return RestartPolicyName.No;

        if (string.Equals(restartPolicy, "always", StringComparison.OrdinalIgnoreCase))
            return RestartPolicyName.Always;
        if (string.Equals(restartPolicy, "unless-stopped", StringComparison.OrdinalIgnoreCase))
            return RestartPolicyName.UnlessStopped;
        if (string.Equals(restartPolicy, "on-failure", StringComparison.OrdinalIgnoreCase))
            return RestartPolicyName.OnFailure;

        return RestartPolicyName.No;
    }

    #endregion
}

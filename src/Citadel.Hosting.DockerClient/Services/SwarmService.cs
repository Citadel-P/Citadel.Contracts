using System.Globalization;
using System.Text;
using System.Text.Json;
using Hosting.Common.ErrorTypes;
using Hosting.Common;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Models.Swarm;
using Hosting.DockerClient.Serializer;
using LightResults;
using Refit;

namespace Hosting.DockerClient.Services;

public interface ISwarmService
{
    Task<Result<IReadOnlyList<SwarmNodeResult>>> ListNodesAsync(
        int maxItems,
        bool includeTaskCounts,
        CancellationToken cancellationToken);
    Task<Result<SwarmNodeResult>> InspectNodeAsync(string nodeId, CancellationToken cancellationToken);
    Task<Result> UpdateNodeAsync(UpdateSwarmNodeCommand command, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmServiceResult>>> ListServicesAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmServiceResult>> InspectServiceAsync(string serviceId, CancellationToken cancellationToken);
    Task<Result<SwarmServiceMutationResult>> CreateServiceAsync(
        CreateSwarmServiceCommand command,
        CancellationToken cancellationToken);
    Task<Result<SwarmServiceMutationResult>> UpdateServiceAsync(
        UpdateSwarmServiceCommand command,
        CancellationToken cancellationToken);
    Task<Result> RestartServiceAsync(string serviceId, CancellationToken cancellationToken);
    Task<Result> DeleteServiceAsync(DeleteSwarmServiceCommand command, CancellationToken cancellationToken);
    Task<Result<SwarmLogsResult>> GetServiceLogsAsync(string serviceId, int tail, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmTaskResult>>> ListTasksAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmTaskResult>> InspectTaskAsync(string taskId, CancellationToken cancellationToken);
    Task<Result<SwarmLogsResult>> GetTaskLogsAsync(string taskId, int tail, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmNetworkResult>>> ListNetworksAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmNetworkResult>> InspectNetworkAsync(string networkId, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmSecretResult>>> ListSecretsAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmSecretResult>> InspectSecretAsync(string secretId, CancellationToken cancellationToken);
    Task<Result<SwarmResourceCreateResult>> CreateSecretAsync(CreateSwarmSecretCommand command, CancellationToken cancellationToken);
    Task<Result> UpdateSecretLabelsAsync(UpdateSwarmSecretLabelsCommand command, CancellationToken cancellationToken);
    Task<Result> DeleteSecretAsync(string secretId, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmConfigResult>>> ListConfigsAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmConfigResult>> InspectConfigAsync(string configId, CancellationToken cancellationToken);
    Task<Result<byte[]>> GetConfigDataAsync(string configId, CancellationToken cancellationToken);
    Task<Result<SwarmResourceCreateResult>> CreateConfigAsync(CreateSwarmConfigCommand command, CancellationToken cancellationToken);
    Task<Result> UpdateConfigLabelsAsync(UpdateSwarmConfigLabelsCommand command, CancellationToken cancellationToken);
    Task<Result> DeleteConfigAsync(string configId, CancellationToken cancellationToken);
    Task<Result<SwarmServiceMutationResult>> CreateSystemServiceAsync(
        CreateSystemSwarmServiceCommand command,
        CancellationToken cancellationToken);
    Task<Result<SwarmServiceMutationResult>> UpdateSystemServiceAsync(
        UpdateSystemSwarmServiceCommand command,
        CancellationToken cancellationToken);
}

internal sealed class SwarmService(IDockerClient dockerClient, IStreamService streamService) : ISwarmService
{
    private const int MaximumListSize = 500;
    private const int MaximumLogLines = 200;
    private const int MaximumLogBytes = 1024 * 1024;
    private const int ReadOnlyFileMode = 292; // 0444
    private const string EmptyFiltersJson = "{}";
    private static readonly string SwarmNetworkFiltersJson = JsonSerializer.Serialize(
        new Dictionary<string, List<string>>(StringComparer.Ordinal) { ["scope"] = ["swarm"] },
        FilterJsonContext.Default.DictionaryStringListString);

    public Task<Result<IReadOnlyList<SwarmNodeResult>>> ListNodesAsync(
        int maxItems,
        bool includeTaskCounts,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            if (!includeTaskCounts)
                return MapNodes(await dockerClient.NodeList(EmptyFiltersJson, cancellationToken), [], maxItems);

            var nodesTask = dockerClient.NodeList(EmptyFiltersJson, cancellationToken);
            var tasksTask = dockerClient.TaskList(ActiveTaskFilters(), cancellationToken);
            await Task.WhenAll(nodesTask, tasksTask);
            return MapNodes(await nodesTask, await tasksTask, maxItems);
        }, cancellationToken);

    public Task<Result<SwarmNodeResult>> InspectNodeAsync(string nodeId, CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var nodeTask = dockerClient.NodeInspect(nodeId, cancellationToken);
            var tasksTask = dockerClient.TaskList(ActiveTaskFilters(nodeId), cancellationToken);
            await Task.WhenAll(nodeTask, tasksTask);
            return MapNode(await nodeTask, CountTasks(await tasksTask, nodeId));
        }, cancellationToken);

    public Task<Result<IReadOnlyList<SwarmServiceResult>>> ListServicesAsync(int maxItems, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapServices(await dockerClient.ServiceList(
            EmptyFiltersJson,
            status: true,
            cancellationToken), maxItems), cancellationToken);

    public Task<Result<SwarmServiceResult>> InspectServiceAsync(
        string serviceId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var serviceTask = dockerClient.ServiceInspect(serviceId, insertDefaults: false, cancellationToken);
            var tasksTask = dockerClient.TaskList(ActiveTaskFilters(serviceId: serviceId), cancellationToken);
            await Task.WhenAll(serviceTask, tasksTask);
            var service = MapService(await serviceTask, includeDefinition: true);
            var counts = CountServiceTasks(await tasksTask, serviceId);
            return service with
            {
                DesiredTaskCount = counts.Desired,
                RunningTaskCount = counts.Running
            };
        }, cancellationToken);

    public Task<Result> UpdateNodeAsync(
        UpdateSwarmNodeCommand command,
        CancellationToken cancellationToken) =>
        ExecuteMutationAsync(async () =>
        {
            var current = await dockerClient.NodeInspect(command.NodeId, cancellationToken);
            if (current.Spec is null)
                throw new InvalidDataException($"Docker Node '{command.NodeId}' has no specification.");

            if (!Enum.TryParse<NodeSpecAvailability>(command.Availability, ignoreCase: true, out var availability))
                throw new InvalidDataException($"Unsupported Docker Node availability '{command.Availability}'.");

            await dockerClient.NodeUpdate(
                command.NodeId,
                command.VersionIndex,
                new NodeSpec
                {
                    Name = current.Spec.Name,
                    Role = current.Spec.Role,
                    Availability = availability,
                    Labels = command.Labels.ToDictionary()
                },
                cancellationToken);
        }, cancellationToken);

    public Task<Result<SwarmServiceMutationResult>> CreateServiceAsync(
        CreateSwarmServiceCommand command,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await dockerClient.ServiceCreate(
                BuildCreateSpec(command.DockerName, command.Spec, command.Labels),
                command.RegistryAuth ?? string.Empty,
                cancellationToken);
            return new SwarmServiceMutationResult(
                response.ID,
                CopyWarnings(response.Warnings));
        }, cancellationToken);

    public Task<Result<SwarmServiceMutationResult>> UpdateServiceAsync(
        UpdateSwarmServiceCommand command,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var current = await dockerClient.ServiceInspect(
                command.ServiceId,
                insertDefaults: false,
                cancellationToken);
            if (current.Spec is null)
                throw new InvalidDataException($"Docker Service '{command.ServiceId}' has no specification.");

            var response = await dockerClient.ServiceUpdate(
                command.ServiceId,
                checked((int)command.VersionIndex),
                RegistryAuthFrom.Spec,
                rollback: string.Empty,
                OverlayUpdateSpec(current.Spec, command.Spec, command.Labels),
                command.RegistryAuth ?? string.Empty,
                cancellationToken);
            return new SwarmServiceMutationResult(null, CopyWarnings(response.Warnings));
        }, cancellationToken);

    public Task<Result> DeleteServiceAsync(
        DeleteSwarmServiceCommand command,
        CancellationToken cancellationToken) =>
        ExecuteMutationAsync(() => dockerClient.ServiceDelete(command.ServiceId, cancellationToken), cancellationToken);

    public Task<Result> RestartServiceAsync(string serviceId, CancellationToken cancellationToken) =>
        ExecuteMutationAsync(async () =>
        {
            var current = await dockerClient.ServiceInspect(
                serviceId,
                insertDefaults: false,
                cancellationToken);
            if (current.Spec is null)
                throw new InvalidDataException($"Docker Service '{serviceId}' has no specification.");
            if (current.Version is null)
                throw new InvalidDataException($"Docker Service '{serviceId}' has no version.");

            var taskTemplate = current.Spec.TaskTemplate ?? new TaskSpec();
            taskTemplate.ForceUpdate = checked((taskTemplate.ForceUpdate ?? 0) + 1);
            await dockerClient.ServiceUpdate(
                serviceId,
                checked((int)current.Version.Index),
                RegistryAuthFrom.Spec,
                rollback: string.Empty,
                new Body4
                {
                    Name = current.Spec.Name,
                    Labels = current.Spec.Labels,
                    TaskTemplate = taskTemplate,
                    Mode = current.Spec.Mode,
                    UpdateConfig = current.Spec.UpdateConfig,
                    RollbackConfig = current.Spec.RollbackConfig,
                    Networks = current.Spec.Networks,
                    EndpointSpec = current.Spec.EndpointSpec
                },
                x_Registry_Auth: string.Empty,
                cancellationToken);
        }, cancellationToken);

    public Task<Result<IReadOnlyList<SwarmTaskResult>>> ListTasksAsync(int maxItems, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapTasks(await dockerClient.TaskList(
            ActiveTaskFilters(),
            cancellationToken), maxItems), cancellationToken);

    public Task<Result<SwarmTaskResult>> InspectTaskAsync(string taskId, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapTask(await dockerClient.TaskInspect(taskId, cancellationToken)), cancellationToken);

    public Task<Result<SwarmLogsResult>> GetServiceLogsAsync(
        string serviceId,
        int tail,
        CancellationToken cancellationToken) =>
        ReadLogsAsync(
            () => dockerClient.ServiceLogs(
                serviceId,
                details: true,
                follow: false,
                stdout: true,
                stderr: true,
                since: 0,
                timestamps: true,
                tail: NormalizeLogLines(tail).ToString(CultureInfo.InvariantCulture),
                cancellationToken),
            cancellationToken);

    public Task<Result<SwarmLogsResult>> GetTaskLogsAsync(
        string taskId,
        int tail,
        CancellationToken cancellationToken) =>
        ReadLogsAsync(
            () => dockerClient.TaskLogs(
                taskId,
                details: false,
                follow: false,
                stdout: true,
                stderr: true,
                since: 0,
                timestamps: true,
                tail: NormalizeLogLines(tail).ToString(CultureInfo.InvariantCulture),
                cancellationToken),
            cancellationToken);

    public Task<Result<IReadOnlyList<SwarmNetworkResult>>> ListNetworksAsync(int maxItems, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapNetworks(await dockerClient.NetworkList(
            SwarmNetworkFiltersJson,
            cancellationToken), maxItems), cancellationToken);

    public Task<Result<SwarmNetworkResult>> InspectNetworkAsync(
        string networkId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapNetwork(await dockerClient.NetworkInspect(
            networkId,
            verbose: false,
            scope: null,
            cancellationToken)), cancellationToken);

    public Task<Result<IReadOnlyList<SwarmSecretResult>>> ListSecretsAsync(int maxItems, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapSecrets(await dockerClient.SecretList(
            EmptyFiltersJson,
            cancellationToken), maxItems), cancellationToken);

    public Task<Result<SwarmSecretResult>> InspectSecretAsync(
        string secretId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapSecret(await dockerClient.SecretInspect(secretId, cancellationToken)), cancellationToken);

    public Task<Result<SwarmResourceCreateResult>> CreateSecretAsync(
        CreateSwarmSecretCommand command,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await dockerClient.SecretCreate(new Body5
            {
                Name = command.Name,
                Data = Convert.ToBase64String(command.Data),
                Labels = command.Labels.ToDictionary()
            }, cancellationToken);
            return new SwarmResourceCreateResult(RequireResourceId(response.ID, "Secret"));
        }, cancellationToken);

    public Task<Result> UpdateSecretLabelsAsync(
        UpdateSwarmSecretLabelsCommand command,
        CancellationToken cancellationToken) =>
        ExecuteMutationAsync(async () =>
        {
            var current = await dockerClient.SecretInspect(command.SecretId, cancellationToken);
            await dockerClient.SecretUpdate(command.SecretId, command.VersionIndex, new SecretSpec
            {
                Name = current.Spec.Name,
                Driver = current.Spec.Driver,
                Templating = current.Spec.Templating,
                Labels = command.Labels.ToDictionary()
            }, cancellationToken);
        }, cancellationToken);

    public Task<Result> DeleteSecretAsync(string secretId, CancellationToken cancellationToken) =>
        ExecuteMutationAsync(() => dockerClient.SecretDelete(secretId, cancellationToken), cancellationToken);

    public Task<Result<IReadOnlyList<SwarmConfigResult>>> ListConfigsAsync(int maxItems, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapConfigs(await dockerClient.ConfigList(
            EmptyFiltersJson,
            cancellationToken), maxItems), cancellationToken);

    public Task<Result<SwarmConfigResult>> InspectConfigAsync(
        string configId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapConfig(await dockerClient.ConfigInspect(configId, cancellationToken)), cancellationToken);

    public Task<Result<byte[]>> GetConfigDataAsync(
        string configId,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var config = await dockerClient.ConfigInspect(configId, cancellationToken);
            return Convert.FromBase64String(config.Spec?.Data ?? string.Empty);
        }, cancellationToken);

    public Task<Result<SwarmResourceCreateResult>> CreateConfigAsync(
        CreateSwarmConfigCommand command,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await dockerClient.ConfigCreate(new Body6
            {
                Name = command.Name,
                Data = Convert.ToBase64String(command.Data),
                Labels = command.Labels.ToDictionary()
            }, cancellationToken);
            return new SwarmResourceCreateResult(RequireResourceId(response.ID, "Config"));
        }, cancellationToken);

    public Task<Result> UpdateConfigLabelsAsync(
        UpdateSwarmConfigLabelsCommand command,
        CancellationToken cancellationToken) =>
        ExecuteMutationAsync(async () =>
        {
            var current = await dockerClient.ConfigInspect(command.ConfigId, cancellationToken);
            await dockerClient.ConfigUpdate(command.ConfigId, command.VersionIndex, new ConfigSpec
            {
                Name = current.Spec.Name,
                Data = current.Spec.Data,
                Templating = current.Spec.Templating,
                Labels = command.Labels.ToDictionary()
            }, cancellationToken);
        }, cancellationToken);

    public Task<Result> DeleteConfigAsync(string configId, CancellationToken cancellationToken) =>
        ExecuteMutationAsync(() => dockerClient.ConfigDelete(configId, cancellationToken), cancellationToken);

    public Task<Result<SwarmServiceMutationResult>> CreateSystemServiceAsync(
        CreateSystemSwarmServiceCommand command,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var response = await dockerClient.ServiceCreate(
                BuildSystemCreateSpec(command),
                string.Empty,
                cancellationToken);
            return new SwarmServiceMutationResult(response.ID, CopyWarnings(response.Warnings));
        }, cancellationToken);

    public Task<Result<SwarmServiceMutationResult>> UpdateSystemServiceAsync(
        UpdateSystemSwarmServiceCommand command,
        CancellationToken cancellationToken) =>
        ExecuteAsync(async () =>
        {
            var current = await dockerClient.ServiceInspect(
                command.ServiceId,
                insertDefaults: false,
                cancellationToken);
            if (current.Spec is null)
                throw new InvalidDataException($"Docker Service '{command.ServiceId}' has no specification.");

            var response = await dockerClient.ServiceUpdate(
                command.ServiceId,
                checked((int)command.VersionIndex),
                RegistryAuthFrom.Spec,
                rollback: string.Empty,
                BuildSystemUpdateSpec(current.Spec, command),
                x_Registry_Auth: string.Empty,
                cancellationToken);
            return new SwarmServiceMutationResult(command.ServiceId, CopyWarnings(response.Warnings));
        }, cancellationToken);

    private static async Task<Result<T>> ExecuteAsync<T>(Func<Task<T>> operation, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            return Result.Success(await operation());
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException exception)
        {
            return exception.ToError<T>();
        }
        catch (Exception exception)
        {
            return Result.Failure<T>(new InternalServerError(exception.Message));
        }
    }

    private static async Task<Result> ExecuteMutationAsync(Func<Task> operation, CancellationToken cancellationToken)
    {
        try
        {
            await operation();
            return Result.Success();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException exception)
        {
            return exception.ToError();
        }
        catch (Exception exception)
        {
            return Result.Failure(new InternalServerError(exception.Message));
        }
    }

    private async Task<Result<SwarmLogsResult>> ReadLogsAsync(
        Func<Task<Stream>> openStream,
        CancellationToken cancellationToken)
    {
        try
        {
            var read = await streamService.ReadStreamForBytesAsync(
                openStream(),
                MaximumLogBytes,
                cancellationToken);
            var lines = new string[read.Chunks.Count];
            for (var index = 0; index < read.Chunks.Count; index++)
                lines[index] = Encoding.UTF8.GetString(read.Chunks[index].Span);

            return Result.Success(new SwarmLogsResult(lines, read.Truncated));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (ApiException exception)
        {
            return exception.ToError<SwarmLogsResult>();
        }
        catch (Exception exception)
        {
            return Result.Failure<SwarmLogsResult>(new InternalServerError(exception.Message));
        }
    }

    private static IReadOnlyList<SwarmNodeResult> MapNodes(
        ICollection<Node> nodes,
        ICollection<Task1> tasks,
        int maxItems)
    {
        var counts = new Dictionary<string, TaskCounts>(StringComparer.Ordinal);
        foreach (var task in tasks)
        {
            if (string.IsNullOrEmpty(task.NodeID))
                continue;

            counts.TryGetValue(task.NodeID, out var count);
            counts[task.NodeID] = new TaskCounts(
                count.Desired + 1,
                count.Running + (task.Status?.State == TaskState.Running ? 1 : 0));
        }

        var ordered = nodes.ToArray();
        Array.Sort(ordered, static (left, right) => string.Compare(
            left.Description?.Hostname ?? left.Spec?.Name,
            right.Description?.Hostname ?? right.Spec?.Name,
            StringComparison.OrdinalIgnoreCase));
        var results = new SwarmNodeResult[Math.Min(ordered.Length, NormalizeLimit(maxItems))];
        for (var index = 0; index < results.Length; index++)
        {
            var node = ordered[index];
            counts.TryGetValue(node.ID ?? string.Empty, out var count);
            results[index] = MapNode(node, count);
        }
        return results;
    }

    private static TaskCounts CountTasks(ICollection<Task1> tasks, string nodeId)
    {
        var desired = 0;
        var running = 0;
        foreach (var task in tasks)
        {
            if (!string.Equals(task.NodeID, nodeId, StringComparison.Ordinal))
                continue;

            desired++;
            if (task.Status?.State == TaskState.Running)
                running++;
        }

        return new TaskCounts(desired, running);
    }

    private static TaskCounts CountServiceTasks(ICollection<Task1> tasks, string serviceId)
    {
        var desired = 0;
        var running = 0;
        foreach (var task in tasks)
        {
            if (!string.Equals(task.ServiceID, serviceId, StringComparison.Ordinal))
                continue;

            desired++;
            if (task.Status?.State == TaskState.Running)
                running++;
        }

        return new TaskCounts(desired, running);
    }

    private static SwarmNodeResult MapNode(Node node, TaskCounts tasks) =>
        new(
            Id: node.ID ?? string.Empty,
            VersionIndex: ToVersionIndex(node.Version?.Index),
            Hostname: node.Description?.Hostname ?? node.Spec?.Name ?? string.Empty,
            Role: MapRole(node.Spec?.Role),
            IsLeader: node.ManagerStatus?.Leader == true,
            Reachability: MapReachability(node.ManagerStatus?.Reachability),
            Status: MapState(node.Status?.State),
            StatusMessage: CleanMessage(node.Status?.Message),
            Availability: MapAvailability(node.Spec?.Availability),
            EngineVersion: node.Description?.Engine?.EngineVersion ?? string.Empty,
            OperatingSystem: node.Description?.Platform?.OS ?? string.Empty,
            Architecture: node.Description?.Platform?.Architecture ?? string.Empty,
            Address: node.Status?.Addr ?? string.Empty,
            Labels: CopyLabels(node.Spec?.Labels),
            RunningTaskCount: tasks.Running,
            DesiredTaskCount: tasks.Desired,
            CreatedAt: ParseTimestamp(node.CreatedAt),
            UpdatedAt: ParseTimestamp(node.UpdatedAt));

    private static IReadOnlyList<SwarmServiceResult> MapServices(ICollection<Service> services, int maxItems)
    {
        var ordered = services.ToArray();
        Array.Sort(ordered, static (left, right) => string.Compare(
            left.Spec?.Name, right.Spec?.Name, StringComparison.OrdinalIgnoreCase));
        var results = new SwarmServiceResult[Math.Min(ordered.Length, NormalizeLimit(maxItems))];
        for (var index = 0; index < results.Length; index++)
            results[index] = MapService(ordered[index], includeDefinition: false);
        return results;
    }

    private static SwarmServiceResult MapService(Service service, bool includeDefinition)
    {
        var spec = service.Spec;
        var taskTemplate = spec?.TaskTemplate;
        var container = taskTemplate?.ContainerSpec;
        var networks = taskTemplate?.Networks ?? spec?.Networks;
        return new SwarmServiceResult(
            service.ID ?? string.Empty,
            ToVersionIndex(service.Version?.Index),
            spec?.Name ?? string.Empty,
            MapServiceMode(spec?.Mode),
            container?.Image ?? string.Empty,
            ToCount(service.ServiceStatus?.RunningTasks),
            ToCount(service.ServiceStatus?.DesiredTasks ?? ToUnsigned(spec?.Mode?.Replicated?.Replicas)),
            service.UpdateStatus?.State?.ToString() ?? "None",
            CleanMessage(service.UpdateStatus?.Message),
            MapPorts(service.Endpoint?.Ports ?? spec?.EndpointSpec?.Ports),
            MapTargets(networks, static value => value.Target),
            MapTargets(container?.Secrets, static value => value.SecretID),
            MapTargets(container?.Configs, static value => value.ConfigID),
            CopyLabels(spec?.Labels),
            ParseTimestamp(service.CreatedAt),
            ParseTimestamp(service.UpdatedAt),
            MapRuntimeHash(spec),
            taskTemplate?.ForceUpdate ?? 0,
            includeDefinition ? MapDefinition(spec) : null,
            includeDefinition ? GetAdoptionWarnings(spec) : null);
    }

    private static string RequireResourceId(string? resourceId, string resourceType)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
            throw new InvalidDataException($"Docker did not return an ID for the created Swarm {resourceType}.");

        return resourceId;
    }

    private static SwarmServiceMutationSpec? MapDefinition(ServiceSpec? spec)
    {
        var task = spec?.TaskTemplate;
        var container = task?.ContainerSpec;
        if (spec is null || task is null || container is null)
            return null;

        var resources = task.Resources;
        var restart = task.RestartPolicy;
        var update = spec.UpdateConfig;
        var networks = task.Networks ?? spec.Networks;
        return new SwarmServiceMutationSpec(
            container.Image ?? string.Empty,
            spec.Mode?.Global is not null ? "Global" : "Replicated",
            spec.Mode?.Replicated?.Replicas is null
                ? null
                : checked((int)spec.Mode.Replicated.Replicas.Value),
            container.Command?.ToArray() ?? [],
            container.Args?.ToArray() ?? [],
            container.Env?.ToArray() ?? [],
            container.User,
            container.Dir,
            container.HealthCheck is null ? null : new SwarmHealthCheckSpec(
                container.HealthCheck.Test?.ToArray() ?? [],
                container.HealthCheck.Interval,
                container.HealthCheck.Timeout,
                container.HealthCheck.Retries,
                container.HealthCheck.StartPeriod),
            container.StopGracePeriod,
            spec.EndpointSpec?.Ports?.Select(static port => new SwarmPortSpec(
                checked((int)(port.TargetPort ?? 0)),
                port.PublishedPort is null ? null : checked((int)port.PublishedPort.Value),
                port.Protocol?.ToString().ToLowerInvariant() ?? "tcp",
                port.PublishMode?.ToString() ?? "Ingress")).ToArray() ?? [],
            MapTargets(networks, static value => value.Target),
            container.Mounts?.Select(static mount => new SwarmMountSpec(
                mount.Type?.ToString() ?? "Volume",
                mount.Source ?? string.Empty,
                mount.Target ?? string.Empty,
                mount.ReadOnly ?? false)).ToArray() ?? [],
            container.Secrets?.Select(static secret => new SwarmSecretReferenceSpec(
                secret.SecretID ?? string.Empty,
                secret.SecretName ?? string.Empty,
                secret.File?.Name ?? secret.SecretName ?? string.Empty)).ToArray() ?? [],
            container.Configs?.Select(static config => new SwarmConfigReferenceSpec(
                config.ConfigID ?? string.Empty,
                config.ConfigName ?? string.Empty,
                config.File?.Name ?? config.ConfigName ?? string.Empty)).ToArray() ?? [],
            resources is null ? null : new SwarmResourceSpec(
                resources.Limits?.NanoCPUs,
                resources.Limits?.MemoryBytes,
                resources.Reservations?.NanoCPUs,
                resources.Reservations?.MemoryBytes),
            task.Placement?.Constraints?.ToArray() ?? [],
            restart is null ? null : new SwarmRestartPolicySpec(
                restart.Condition?.ToString() ?? "Any",
                restart.Delay,
                restart.MaxAttempts is null ? null : checked((int)restart.MaxAttempts.Value),
                restart.Window),
            update is null ? null : new SwarmUpdatePolicySpec(
                update.Parallelism is null ? 1 : checked((int)update.Parallelism.Value),
                update.Delay,
                update.Order?.ToString() ?? "StopFirst",
                update.FailureAction?.ToString() ?? "Pause"),
            checked((int)(task.ForceUpdate ?? 0)));
    }

    private static IReadOnlyList<string> GetAdoptionWarnings(ServiceSpec? spec)
    {
        if (spec is null)
            return ["Docker did not return a Service definition."];

        var warnings = new List<string>();
        if (spec.RollbackConfig is not null)
            warnings.Add("Custom rollback settings are not represented by managed Services.");
        if (spec.EndpointSpec?.Mode is not null
            && spec.EndpointSpec.Mode != EndpointSpecMode.Vip)
            warnings.Add("DNS round-robin endpoint mode is not represented by managed Services.");
        if (spec.TaskTemplate?.LogDriver is not null)
            warnings.Add("Custom log driver settings are not represented by managed Services.");
        return warnings;
    }

    private static string MapRuntimeHash(ServiceSpec? spec)
    {
        var task = spec?.TaskTemplate;
        var container = task?.ContainerSpec;
        var resources = task?.Resources;
        var restart = task?.RestartPolicy;
        var update = spec?.UpdateConfig;
        var networks = task?.Networks ?? spec?.Networks;
        return SwarmServiceRuntimeStateHasher.Hash(new SwarmServiceRuntimeState(
            container?.Image ?? string.Empty,
            spec?.Mode?.Global is not null ? "global" : "replicated",
            spec?.Mode?.Replicated?.Replicas,
            container?.Command?.ToArray() ?? [],
            container?.Args?.ToArray() ?? [],
            container?.Env?.ToArray() ?? [],
            container?.User,
            container?.Dir,
            container?.HealthCheck?.Test?.ToArray() ?? [],
            container?.HealthCheck?.Interval,
            container?.HealthCheck?.Timeout,
            container?.HealthCheck?.Retries,
            container?.HealthCheck?.StartPeriod,
            container?.StopGracePeriod,
            spec?.EndpointSpec?.Ports?.Select(static value =>
                $"{value.TargetPort}/{value.PublishedPort}/{value.Protocol?.ToString().ToLowerInvariant()}/{value.PublishMode?.ToString().ToLowerInvariant()}").ToArray() ?? [],
            MapTargets(networks, static value => value.Target),
            container?.Mounts?.Select(static value =>
                $"{value.Type?.ToString().ToLowerInvariant()}/{value.Source}/{value.Target}/{value.ReadOnly ?? false}").ToArray() ?? [],
            container?.Secrets?.Select(static value =>
                $"{value.SecretID}/{value.SecretName}/{value.File?.Name}").ToArray() ?? [],
            container?.Configs?.Select(static value =>
                $"{value.ConfigID}/{value.ConfigName}/{value.File?.Name}").ToArray() ?? [],
            resources?.Limits?.NanoCPUs,
            resources?.Limits?.MemoryBytes,
            resources?.Reservations?.NanoCPUs,
            resources?.Reservations?.MemoryBytes,
            task?.Placement?.Constraints?.ToArray() ?? [],
            restart?.Condition?.ToString(),
            restart?.Delay,
            restart?.MaxAttempts,
            restart?.Window,
            update?.Parallelism,
            update?.Delay,
            update?.Order?.ToString(),
            update?.FailureAction?.ToString(),
            CopyConfiguredLabels(spec?.Labels)));
    }

    private static IReadOnlyList<SwarmTaskResult> MapTasks(ICollection<Task1> tasks, int maxItems)
    {
        var ordered = tasks.ToArray();
        Array.Sort(ordered, static (left, right) => Nullable.Compare(
            ParseTimestamp(right.Status?.Timestamp), ParseTimestamp(left.Status?.Timestamp)));
        var results = new SwarmTaskResult[Math.Min(ordered.Length, NormalizeLimit(maxItems))];
        for (var index = 0; index < results.Length; index++)
            results[index] = MapTask(ordered[index]);
        return results;
    }

    private static SwarmTaskResult MapTask(Task1 task) =>
        new(
            task.ID ?? string.Empty,
            ToVersionIndex(task.Version?.Index),
            task.Name ?? string.Empty,
            task.ServiceID ?? string.Empty,
            task.Slot,
            task.NodeID ?? string.Empty,
            task.DesiredState?.ToString() ?? "Unknown",
            task.Status?.State?.ToString() ?? "Unknown",
            CleanMessage(task.Status?.Message),
            CleanMessage(task.Status?.Err),
            task.Spec?.ContainerSpec?.Image ?? string.Empty,
            MapPorts(task.Status?.PortStatus?.Ports),
            ParseTimestamp(task.Status?.Timestamp),
            ParseTimestamp(task.CreatedAt),
            ParseTimestamp(task.UpdatedAt),
            CleanMessage(task.Status?.ContainerStatus?.ContainerID));

    private static IReadOnlyList<SwarmNetworkResult> MapNetworks(ICollection<Network> networks, int maxItems)
    {
        var ordered = networks.ToArray();
        Array.Sort(ordered, static (left, right) =>
            string.Compare(left.Name, right.Name, StringComparison.OrdinalIgnoreCase));
        var results = new SwarmNetworkResult[Math.Min(ordered.Length, NormalizeLimit(maxItems))];
        for (var index = 0; index < results.Length; index++)
            results[index] = MapNetwork(ordered[index]);
        return results;
    }

    private static SwarmNetworkResult MapNetwork(Network network) =>
        new(
            network.Id ?? string.Empty,
            network.Name ?? string.Empty,
            network.Scope ?? string.Empty,
            network.Driver ?? string.Empty,
            network.Attachable == true,
            network.Internal == true,
            network.Ingress == true,
            network.Options?.ContainsKey("encrypted") == true,
            network.EnableIPv6 == true,
            MapTargets(network.IPAM?.Config, static value => value.Subnet),
            CopyLabels(network.Labels),
            ParseTimestamp(network.Created));

    private static IReadOnlyList<SwarmSecretResult> MapSecrets(ICollection<Secret> secrets, int maxItems)
    {
        var ordered = secrets.ToArray();
        Array.Sort(ordered, static (left, right) => string.Compare(
            left.Spec?.Name, right.Spec?.Name, StringComparison.OrdinalIgnoreCase));
        var results = new SwarmSecretResult[Math.Min(ordered.Length, NormalizeLimit(maxItems))];
        for (var index = 0; index < results.Length; index++)
            results[index] = MapSecret(ordered[index]);
        return results;
    }

    private static SwarmSecretResult MapSecret(Secret secret) =>
        new(
            secret.ID ?? string.Empty,
            ToVersionIndex(secret.Version?.Index),
            secret.Spec?.Name ?? string.Empty,
            CleanMessage(secret.Spec?.Driver?.Name),
            CopyLabels(secret.Spec?.Labels),
            ParseTimestamp(secret.CreatedAt),
            ParseTimestamp(secret.UpdatedAt));

    private static IReadOnlyList<SwarmConfigResult> MapConfigs(ICollection<Config> configs, int maxItems)
    {
        var ordered = configs.ToArray();
        Array.Sort(ordered, static (left, right) => string.Compare(
            left.Spec?.Name, right.Spec?.Name, StringComparison.OrdinalIgnoreCase));
        var results = new SwarmConfigResult[Math.Min(ordered.Length, NormalizeLimit(maxItems))];
        for (var index = 0; index < results.Length; index++)
            results[index] = MapConfig(ordered[index]);
        return results;
    }

    private static SwarmConfigResult MapConfig(Config config) =>
        new(
            config.ID ?? string.Empty,
            ToVersionIndex(config.Version?.Index),
            config.Spec?.Name ?? string.Empty,
            CleanMessage(config.Spec?.Templating?.Name),
            CopyLabels(config.Spec?.Labels),
            ParseTimestamp(config.CreatedAt),
            ParseTimestamp(config.UpdatedAt));

    private static IReadOnlyDictionary<string, string> CopyLabels(IDictionary<string, string>? labels) =>
        labels is { Count: > 0 }
            ? new Dictionary<string, string>(labels, StringComparer.Ordinal)
            : new Dictionary<string, string>(StringComparer.Ordinal);

    private static Body3 BuildCreateSpec(
        string dockerName,
        SwarmServiceMutationSpec spec,
        IReadOnlyDictionary<string, string> labels) =>
        new()
        {
            Name = dockerName,
            Labels = labels.ToDictionary(StringComparer.Ordinal),
            TaskTemplate = BuildTaskSpec(spec, current: null),
            Mode = BuildMode(spec),
            UpdateConfig = BuildUpdateConfig(spec.UpdatePolicy),
            EndpointSpec = BuildEndpointSpec(spec.Ports),
            Networks = []
        };

    private static Body3 BuildSystemCreateSpec(CreateSystemSwarmServiceCommand command) => new()
    {
        Name = command.DockerName,
        Labels = command.Labels.ToDictionary(StringComparer.Ordinal),
        TaskTemplate = BuildSystemTaskSpec(command.Spec, command.ContainerLabels),
        Mode = new Mode { Global = new object() },
        UpdateConfig = BuildSystemUpdateConfig(),
        RollbackConfig = BuildSystemRollbackConfig(),
        EndpointSpec = new EndpointSpec { Mode = EndpointSpecMode.Vip, Ports = [] },
        Networks = []
    };

    private static Body4 BuildSystemUpdateSpec(
        ServiceSpec current,
        UpdateSystemSwarmServiceCommand command) => new()
    {
        Name = current.Name,
        Labels = command.Labels.ToDictionary(StringComparer.Ordinal),
        TaskTemplate = BuildSystemTaskSpec(command.Spec, command.ContainerLabels),
        Mode = new Mode { Global = new object() },
        UpdateConfig = BuildSystemUpdateConfig(),
        RollbackConfig = BuildSystemRollbackConfig(),
        EndpointSpec = new EndpointSpec { Mode = EndpointSpecMode.Vip, Ports = [] },
        Networks = []
    };

    private static TaskSpec BuildSystemTaskSpec(
        SystemSwarmServiceSpec spec,
        IReadOnlyDictionary<string, string> containerLabels)
    {
        var mounts = new List<Mount>(3)
        {
            new()
            {
                Type = MountType.Bind,
                Source = "/var/run/docker.sock",
                Target = "/var/run/docker.sock",
                ReadOnly = false
            },
            new()
            {
                Type = MountType.Volume,
                Source = spec.StateVolumeName,
                Target = "/app/data",
                ReadOnly = false
            },
            new()
            {
                Type = MountType.Tmpfs,
                Target = "/tmp",
                ReadOnly = false,
                TmpfsOptions = new TmpfsOptions { SizeBytes = 64 * 1024 * 1024, Mode = 448 }
            }
        };

        var configs = string.IsNullOrWhiteSpace(spec.CaConfigId)
            ? []
            : new Configs[]
            {
                new()
                {
                    ConfigID = spec.CaConfigId,
                    ConfigName = spec.CaConfigName,
                    File = new File2
                    {
                        Name = "citadel-core-ca.crt",
                        UID = "0",
                        GID = "0",
                        Mode = ReadOnlyFileMode
                    }
                }
            };

        return new TaskSpec
        {
            ContainerSpec = new ContainerSpec
            {
                Image = spec.Image,
                Labels = containerLabels.ToDictionary(StringComparer.Ordinal),
                Env = spec.Environment.ToArray(),
                User = "0",
                ReadOnly = true,
                Init = true,
                Privileges = new Privileges { NoNewPrivileges = true },
                Mounts = mounts,
                Secrets =
                [
                    new Secrets
                    {
                        SecretID = spec.BootstrapSecretId,
                        SecretName = spec.BootstrapSecretName,
                        File = new File
                        {
                            Name = "citadel-edge-bootstrap",
                            UID = "0",
                            GID = "0",
                            Mode = 256
                        }
                    }
                ],
                Configs = configs,
                CapabilityDrop = ["ALL"],
                StopGracePeriod = spec.StopGracePeriodNanoseconds,
                HealthCheck = new HealthConfig
                {
                    Test = ["CMD-SHELL", "wget -q -O - http://127.0.0.1:9000/health >/dev/null || exit 1"],
                    Interval = 30_000_000_000,
                    Timeout = 5_000_000_000,
                    Retries = 3,
                    StartPeriod = 10_000_000_000
                }
            },
            Resources = new Resources2
            {
                Limits = new Limit
                {
                    NanoCPUs = spec.LimitNanoCpus,
                    MemoryBytes = spec.LimitMemoryBytes,
                    Pids = spec.PidsLimit
                }
            },
            Placement = new Placement
            {
                Constraints =
                [
                    "node.platform.os == linux",
                    $"node.id != {spec.ManagerNodeId}"
                ],
                Platforms = spec.SupportedArchitectures
                    .Select(static architecture => new Platform
                    {
                        OS = "linux",
                        Architecture = architecture
                    })
                    .ToArray()
            },
            RestartPolicy = new RestartPolicy2
            {
                Condition = RestartPolicy2Condition.Any,
                Delay = 5_000_000_000
            },
            LogDriver = new LogDriver
            {
                Name = "json-file",
                Options = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["max-size"] = "10m",
                    ["max-file"] = "3"
                }
            }
        };
    }

    private static UpdateConfig BuildSystemUpdateConfig() => new()
    {
        Parallelism = 1,
        Delay = 0,
        FailureAction = UpdateConfigFailureAction.Rollback,
        Monitor = 30_000_000_000,
        MaxFailureRatio = 0,
        Order = UpdateConfigOrder.StopFirst
    };

    private static RollbackConfig BuildSystemRollbackConfig() => new()
    {
        Parallelism = 1,
        Delay = 0,
        FailureAction = RollbackConfigFailureAction.Pause,
        Monitor = 30_000_000_000,
        MaxFailureRatio = 0,
        Order = RollbackConfigOrder.StopFirst
    };

    private static Body4 OverlayUpdateSpec(
        ServiceSpec current,
        SwarmServiceMutationSpec desired,
        IReadOnlyDictionary<string, string> labels)
    {
        return new Body4
        {
            Name = current.Name,
            Labels = labels.ToDictionary(StringComparer.Ordinal),
            TaskTemplate = BuildTaskSpec(desired, current.TaskTemplate),
            Mode = BuildMode(desired),
            UpdateConfig = BuildUpdateConfig(desired.UpdatePolicy),
            RollbackConfig = current.RollbackConfig,
            Networks = current.Networks,
            EndpointSpec = BuildEndpointSpec(desired.Ports)
        };
    }

    private static IReadOnlyDictionary<string, string> CopyConfiguredLabels(IDictionary<string, string>? labels) =>
        labels is null
            ? new Dictionary<string, string>(StringComparer.Ordinal)
            : labels
                .Where(static pair => !pair.Key.StartsWith("com.citadel.", StringComparison.OrdinalIgnoreCase))
                .ToDictionary(static pair => pair.Key, static pair => pair.Value, StringComparer.Ordinal);

    private static TaskSpec BuildTaskSpec(SwarmServiceMutationSpec desired, TaskSpec? current)
    {
        var task = current ?? new TaskSpec();
        var container = task.ContainerSpec ?? new ContainerSpec();
        container.Image = desired.Image;
        container.Command = desired.Command.ToArray();
        container.Args = desired.Arguments.ToArray();
        container.Env = desired.Environment.ToArray();
        container.User = desired.User;
        container.Dir = desired.WorkingDirectory;
        container.StopGracePeriod = desired.StopGracePeriodNanoseconds;
        container.HealthCheck = desired.HealthCheck is null
            ? null
            : new HealthConfig
            {
                Test = desired.HealthCheck.Test.ToArray(),
                Interval = desired.HealthCheck.IntervalNanoseconds,
                Timeout = desired.HealthCheck.TimeoutNanoseconds,
                Retries = desired.HealthCheck.Retries,
                StartPeriod = desired.HealthCheck.StartPeriodNanoseconds
            };
        container.Mounts = desired.Mounts.Select(static mount => new Mount
        {
            Type = string.Equals(mount.Kind, "Bind", StringComparison.OrdinalIgnoreCase) ? MountType.Bind : MountType.Volume,
            Source = mount.Source,
            Target = mount.Target,
            ReadOnly = mount.ReadOnly
        }).ToArray();
        container.Secrets = desired.Secrets.Select(static secret => new Secrets
        {
            SecretID = secret.Id,
            SecretName = secret.Name,
            File = new File
            {
                Name = secret.TargetName,
                UID = "0",
                GID = "0",
                Mode = ReadOnlyFileMode
            }
        }).ToArray();
        container.Configs = desired.Configs.Select(static config => new Configs
        {
            ConfigID = config.Id,
            ConfigName = config.Name,
            File = new File2
            {
                Name = config.TargetName,
                UID = "0",
                GID = "0",
                Mode = ReadOnlyFileMode
            }
        }).ToArray();

        task.ContainerSpec = container;
        task.ForceUpdate = desired.ForceUpdate > 0
            ? (current?.ForceUpdate ?? 0) + desired.ForceUpdate
            : current?.ForceUpdate ?? 0;
        task.Networks = desired.NetworkIds.Select(static id => new NetworkAttachmentConfig { Target = id }).ToArray();
        task.Resources = desired.Resources is null
            ? null
            : new Resources2
            {
                Limits = new Limit
                {
                    NanoCPUs = desired.Resources.LimitNanoCpus,
                    MemoryBytes = desired.Resources.LimitMemoryBytes
                },
                Reservations = new ResourceObject
                {
                    NanoCPUs = desired.Resources.ReservationNanoCpus,
                    MemoryBytes = desired.Resources.ReservationMemoryBytes
                }
            };
        task.Placement = desired.PlacementConstraints.Count == 0
            ? null
            : new Placement { Constraints = desired.PlacementConstraints.ToArray() };
        task.RestartPolicy = desired.RestartPolicy is null
            ? null
            : new RestartPolicy2
            {
                Condition = desired.RestartPolicy.Condition.ToLowerInvariant() switch
                {
                    "none" => RestartPolicy2Condition.None,
                    "onfailure" or "on-failure" => RestartPolicy2Condition.OnFailure,
                    _ => RestartPolicy2Condition.Any
                },
                Delay = desired.RestartPolicy.DelayNanoseconds,
                MaxAttempts = desired.RestartPolicy.MaximumAttempts,
                Window = desired.RestartPolicy.WindowNanoseconds
            };
        return task;
    }

    private static Mode BuildMode(SwarmServiceMutationSpec spec) =>
        string.Equals(spec.SchedulingMode, "Global", StringComparison.OrdinalIgnoreCase)
            ? new Mode { Global = new object() }
            : new Mode { Replicated = new Replicated { Replicas = spec.Replicas } };

    private static UpdateConfig? BuildUpdateConfig(SwarmUpdatePolicySpec? policy) =>
        policy is null
            ? null
            : new UpdateConfig
            {
                Parallelism = policy.Parallelism,
                Delay = policy.DelayNanoseconds,
                Order = string.Equals(policy.Order, "StartFirst", StringComparison.OrdinalIgnoreCase)
                    ? UpdateConfigOrder.StartFirst
                    : UpdateConfigOrder.StopFirst,
                FailureAction = policy.FailureAction.ToLowerInvariant() switch
                {
                    "continue" => UpdateConfigFailureAction.Continue,
                    "rollback" => UpdateConfigFailureAction.Rollback,
                    _ => UpdateConfigFailureAction.Pause
                }
            };

    private static EndpointSpec BuildEndpointSpec(IReadOnlyList<SwarmPortSpec> ports) => new()
    {
        Mode = EndpointSpecMode.Vip,
        Ports = ports.Select(static port => new EndpointPortConfig
        {
            TargetPort = port.TargetPort,
            PublishedPort = port.PublishedPort,
            Protocol = port.Protocol.ToLowerInvariant() switch
            {
                "udp" => EndpointPortConfigProtocol.Udp,
                "sctp" => EndpointPortConfigProtocol.Sctp,
                _ => EndpointPortConfigProtocol.Tcp
            },
            PublishMode = string.Equals(port.PublishMode, "Host", StringComparison.OrdinalIgnoreCase)
                ? EndpointPortConfigPublishMode.Host
                : EndpointPortConfigPublishMode.Ingress
        }).ToArray()
    };

    private static IReadOnlyList<string> CopyWarnings(ICollection<string>? warnings) =>
        warnings is null || warnings.Count == 0 ? [] : warnings.ToArray();

    private static IReadOnlyList<string> MapTargets<T>(ICollection<T>? values, Func<T, string?> select)
    {
        if (values is null || values.Count == 0)
            return [];
        return values
            .Select(select)
            .Where(static value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .Select(static value => value!)
            .ToArray();
    }

    private static IReadOnlyList<string> MapPorts(ICollection<EndpointPortConfig>? ports)
    {
        if (ports is null || ports.Count == 0)
            return [];
        var result = new string[ports.Count];
        var index = 0;
        foreach (var port in ports)
        {
            var target = port.TargetPort?.ToString(CultureInfo.InvariantCulture) ?? "?";
            var published = port.PublishedPort?.ToString(CultureInfo.InvariantCulture);
            var protocol = port.Protocol?.ToString().ToLowerInvariant() ?? "tcp";
            var mode = port.PublishMode?.ToString().ToLowerInvariant() ?? "ingress";
            result[index++] = published is null
                ? $"{target}/{protocol}"
                : $"{published}:{target}/{protocol} ({mode})";
        }
        return result;
    }

    private static string ActiveTaskFilters(string? nodeId = null, string? serviceId = null)
    {
        Dictionary<string, List<string>> filters = new(StringComparer.Ordinal)
        {
            ["desired-state"] = ["running"]
        };
        if (!string.IsNullOrEmpty(nodeId))
            filters["node"] = [nodeId];
        if (!string.IsNullOrEmpty(serviceId))
            filters["service"] = [serviceId];

        return JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString);
    }

    private static long ToVersionIndex(ulong? versionIndex) =>
        versionIndex is null ? 0 : checked((long)versionIndex.Value);

    private static int NormalizeLimit(int requested) =>
        requested == int.MaxValue
            ? int.MaxValue
            : requested <= 0 ? MaximumListSize : Math.Min(requested, MaximumListSize);

    private static int NormalizeLogLines(int requested) => Math.Clamp(requested, 1, MaximumLogLines);

    private static int ToCount(ulong? count) => count is null ? 0 : checked((int)count.Value);
    private static ulong? ToUnsigned(long? count) => count is null or < 0 ? null : checked((ulong)count.Value);

    private static DateTimeOffset? ParseTimestamp(string? value) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var timestamp)
            ? timestamp
            : null;

    private static string? CleanMessage(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;
        return value.Length <= 1000 ? value : value[..1000];
    }

    private static string MapServiceMode(Mode? mode) => mode switch
    {
        { Replicated: not null } => "Replicated",
        { Global: not null } => "Global",
        { ReplicatedJob: not null } => "Replicated job",
        { GlobalJob: not null } => "Global job",
        _ => "Unknown"
    };

    private static string MapRole(NodeSpecRole? value) => value switch
    {
        NodeSpecRole.Worker => "Worker",
        NodeSpecRole.Manager => "Manager",
        _ => "Unknown"
    };

    private static string MapAvailability(NodeSpecAvailability? value) => value switch
    {
        NodeSpecAvailability.Active => "Active",
        NodeSpecAvailability.Pause => "Pause",
        NodeSpecAvailability.Drain => "Drain",
        _ => "Unknown"
    };

    private static string MapState(NodeState? value) => value switch
    {
        NodeState.Down => "Down",
        NodeState.Ready => "Ready",
        NodeState.Disconnected => "Disconnected",
        NodeState.Unknown => "Unknown",
        _ => "Unknown"
    };

    private static string MapReachability(Reachability? value) => value switch
    {
        Reachability.Reachable => "Reachable",
        Reachability.Unreachable => "Unreachable",
        Reachability.Unknown => "Unknown",
        _ => "Unknown"
    };

    private readonly record struct TaskCounts(int Desired, int Running);
}

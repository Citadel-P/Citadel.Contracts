using System.Globalization;
using System.Text;
using System.Text.Json;
using Hosting.Common.ErrorTypes;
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
    Task<Result<IReadOnlyList<SwarmServiceResult>>> ListServicesAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmServiceResult>> InspectServiceAsync(string serviceId, CancellationToken cancellationToken);
    Task<Result<SwarmLogsResult>> GetServiceLogsAsync(string serviceId, int tail, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmTaskResult>>> ListTasksAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmTaskResult>> InspectTaskAsync(string taskId, CancellationToken cancellationToken);
    Task<Result<SwarmLogsResult>> GetTaskLogsAsync(string taskId, int tail, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmNetworkResult>>> ListNetworksAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmNetworkResult>> InspectNetworkAsync(string networkId, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmSecretResult>>> ListSecretsAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmSecretResult>> InspectSecretAsync(string secretId, CancellationToken cancellationToken);
    Task<Result> CreateSecretAsync(CreateSwarmSecretCommand command, CancellationToken cancellationToken);
    Task<Result> UpdateSecretLabelsAsync(UpdateSwarmSecretLabelsCommand command, CancellationToken cancellationToken);
    Task<Result> DeleteSecretAsync(string secretId, CancellationToken cancellationToken);
    Task<Result<IReadOnlyList<SwarmConfigResult>>> ListConfigsAsync(int maxItems, CancellationToken cancellationToken);
    Task<Result<SwarmConfigResult>> InspectConfigAsync(string configId, CancellationToken cancellationToken);
    Task<Result<byte[]>> GetConfigDataAsync(string configId, CancellationToken cancellationToken);
    Task<Result> CreateConfigAsync(CreateSwarmConfigCommand command, CancellationToken cancellationToken);
    Task<Result> UpdateConfigLabelsAsync(UpdateSwarmConfigLabelsCommand command, CancellationToken cancellationToken);
    Task<Result> DeleteConfigAsync(string configId, CancellationToken cancellationToken);
}

internal sealed class SwarmService(IDockerClient dockerClient, IStreamService streamService) : ISwarmService
{
    private const int MaximumListSize = 500;
    private const int MaximumLogLines = 200;
    private const int MaximumLogBytes = 1024 * 1024;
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
            var service = MapService(await serviceTask);
            var counts = CountServiceTasks(await tasksTask, serviceId);
            return service with
            {
                DesiredTaskCount = counts.Desired,
                RunningTaskCount = counts.Running
            };
        }, cancellationToken);

    public Task<Result<SwarmLogsResult>> GetServiceLogsAsync(
        string serviceId,
        int tail,
        CancellationToken cancellationToken) =>
        ReadLogsAsync(
            () => dockerClient.ServiceLogs(
                serviceId,
                details: false,
                follow: false,
                stdout: true,
                stderr: true,
                since: 0,
                timestamps: true,
                tail: NormalizeLogLines(tail).ToString(CultureInfo.InvariantCulture),
                cancellationToken),
            cancellationToken);

    public Task<Result<IReadOnlyList<SwarmTaskResult>>> ListTasksAsync(int maxItems, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapTasks(await dockerClient.TaskList(
            ActiveTaskFilters(),
            cancellationToken), maxItems), cancellationToken);

    public Task<Result<SwarmTaskResult>> InspectTaskAsync(string taskId, CancellationToken cancellationToken) =>
        ExecuteAsync(async () => MapTask(await dockerClient.TaskInspect(taskId, cancellationToken)), cancellationToken);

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

    public Task<Result> CreateSecretAsync(
        CreateSwarmSecretCommand command,
        CancellationToken cancellationToken) =>
        ExecuteMutationAsync(async () =>
        {
            await dockerClient.SecretCreate(new Body5
            {
                Name = command.Name,
                Data = Convert.ToBase64String(command.Data),
                Labels = command.Labels.ToDictionary()
            }, cancellationToken);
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

    public Task<Result> CreateConfigAsync(
        CreateSwarmConfigCommand command,
        CancellationToken cancellationToken) =>
        ExecuteMutationAsync(async () =>
        {
            await dockerClient.ConfigCreate(new Body6
            {
                Name = command.Name,
                Data = Convert.ToBase64String(command.Data),
                Labels = command.Labels.ToDictionary()
            }, cancellationToken);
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
            results[index] = MapService(ordered[index]);
        return results;
    }

    private static SwarmServiceResult MapService(Service service)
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
            ParseTimestamp(service.UpdatedAt));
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
        requested <= 0 ? MaximumListSize : Math.Min(requested, MaximumListSize);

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

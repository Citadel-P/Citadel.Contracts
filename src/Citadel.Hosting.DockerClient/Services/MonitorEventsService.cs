using System.Runtime.CompilerServices;
using System.Text.Json;
using Hosting.Common.ObjectPoolManager;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Platforms;
using Hosting.DockerClient.Serializer;

namespace Hosting.DockerClient.Services;

public interface IMonitorEventsService
{
    IAsyncEnumerable<DaemonEventResult> StreamEvents(CancellationToken cancellationToken);
}

internal class MonitorEventsService(
    IDockerClient dockerClient,
    IObjectPoolManager objectPoolManager,
    IContainerService containerService,
    IStreamService streamUtilService,
    ICacheService cacheService) : IMonitorEventsService
{
    public async IAsyncEnumerable<DaemonEventResult> StreamEvents([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var tsc = dockerClient.SystemEvents(null, null, null, cancellationToken);
        var events = streamUtilService.MonitorStreamForMessagesAsync<EventMessage>(tsc, MonitorEventsJsonContext.Default.EventMessage, cancellationToken);
        await foreach (var ev in events)
        {
            var result = await GetEvent(ev, cancellationToken);
            if (result != null)
            {
                yield return result;
            }
        }
    }

    private async Task<DaemonEventResult?> GetEvent(EventMessage message, CancellationToken cancellationToken)
    {
        return message?.Type switch
        {
            EventMessageType.Container => await GetContainerEvent(message, cancellationToken),
            _ => null,
        };
    }

    private static bool IsContainerOffline(string action)
       => action == "stop" || action == "pause" || action == "destroy" || action == "create";

    private async Task<DaemonEventResult?> GetContainerEvent(EventMessage @event, CancellationToken cancellationToken)
    {
        if (@event.Action == "kill" || @event.Action == "die" || @event.Action.StartsWith("exec_"))
            return null;

        var containerStat = IsContainerOffline(@event.Action)
            ? new ContainerStatResult(cpuUsage: 0, memoryLimit: 0, memoryActive: 0, memoryCache: 0, rxBytes: 0, txBytes: 0)
            : await GetContainerStats(@event.Actor.ID, cancellationToken);

        var container = new ContainerResult
        (
            id: @event.Actor.ID, 
            containerStat: containerStat
        );

        if (@event.Action != "destroy")
        {
            var filters = objectPoolManager.Get<Dictionary<string, List<string>>>();
            filters.Clear();
            filters["id"] = [@event.Actor.ID];
            try
            {
                await Task.Delay(500, cancellationToken);
                var containerList = await dockerClient.ContainerList(true, null, null, JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString), cancellationToken);
                if (containerList is List<ContainerSummary> list && list.Count > 0)
                {
                    container = ContainerMappers.Map(list[0]);
                }
            }
            finally             
            {
                objectPoolManager.Return(filters);
            }
        }

        return new DaemonEventResult
        (
            id: await cacheService.GetDaemonId(cancellationToken),
            action: @event.Action,
            containerId: @event.Actor.ID,
            type: EventMessageType.Container,
            container: container
        );
    }

    private async Task<ContainerStatResult> GetContainerStats(string containerId, CancellationToken cancellationToken)
    {
        var containerStat = await containerService.GetStats(containerId, cancellationToken);
        return containerStat ?? new ContainerStatResult(cpuUsage: 0, memoryLimit: 0, memoryCache: 0, memoryActive: 0, rxBytes: 0, txBytes: 0 );
    }

    private void HandleImageEvent(EventMessage message)
    {
        // todo
    }

    private void HandleVolumeEvent(EventMessage message)
    {
        // todo
    }

    private void HandleNetworkEvent(EventMessage message)
    {
        // todo
    }

    private void HandleSecretEvent(EventMessage message)
    {
        // todo
    }

    private void HandleNodeEvent(EventMessage message)
    {
        // todo
    }

    private void HandleServiceEvent(EventMessage message)
    {
        // todo
    }

    private void HandleConfigEvent(EventMessage message)
    {
        // todo
    }
}

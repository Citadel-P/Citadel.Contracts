using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Hosting.Common;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Platforms;
using Hosting.DockerClient.Serializer;
using Microsoft.Extensions.Hosting;

namespace Hosting.DockerClient.Services;

public interface IMonitorEventsService
{
    IAsyncEnumerable<DaemonEventResult> StreamEvents(CancellationToken cancellationToken);
}

internal class MonitorEventsService(
    IDockerClient dockerClient,
    IImageService imageService,
    IContainerService containerService,
    IStreamService streamUtilService) : IMonitorEventsService, IHostedService
{
    private readonly Channel<EventMessage> channel = Channel.CreateBounded<EventMessage>(Helpers.ChannelDefaultOptions());
    private readonly Lock @lock = new();
    private Task? producerTask;

    private async Task ProduceEvents(CancellationToken cancellationToken)
    {
        try
        {
            var tsc = dockerClient.SystemEvents(null, null, null, cancellationToken);
            var events = streamUtilService.MonitorStreamForMessagesAsync<EventMessage>(tsc, MonitorEventsJsonContext.Default.EventMessage, cancellationToken);

            await foreach (var ev in events.WithCancellation(cancellationToken))
            {
                await channel.Writer.WriteAsync(ev, cancellationToken);
            }

            channel.Writer.TryComplete();
        }
        catch (OperationCanceledException)
        {
            channel.Writer.TryComplete();
        }
        catch (Exception ex)
        {
            channel.Writer.TryComplete(ex);
        }
    }

    public async IAsyncEnumerable<DaemonEventResult> StreamEvents([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var ev in channel.Reader.ReadAllAsync(cancellationToken))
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
            EventMessageType.Image => await GetImageEvent(message, cancellationToken),
            _ => null,
        };
    }

    private async Task<DaemonEventResult?> GetContainerEvent(EventMessage @event, CancellationToken cancellationToken)
    {
        Dictionary<string, List<string>> filters = [];
        if (@event.Action == "kill" || @event.Action == "die" || @event.Action.StartsWith("exec_"))
            return null;

        var containerStat = IsContainerOffline(@event.Action)
            ? new ContainerStatResult(CpuUsage: 0, MemoryLimit: 0, MemoryActive: 0, MemoryCache: 0, RxBytes: 0, TxBytes: 0)
            : await GetContainerStats(@event.Actor.ID, cancellationToken);

        var container = new ContainerResult
        (
            Id: @event.Actor.ID, 
            ContainerStat: containerStat
        );

        if (@event.Action != "destroy")
        {
            filters["id"] = [@event.Actor.ID];
            
            var containerList = await dockerClient.ContainerList(true, null, null, JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString), cancellationToken);
            if (containerList is List<ContainerSummary> list && list.Count > 0)
            {
                container = ContainerMappers.Map(list[0]);
            }
        }
        
        return new DaemonContainerResult
        {
            Action = @event.Action,
            ContainerId = @event.Actor.ID,
            Container = container
        };
    }

    private async Task<ContainerStatResult> GetContainerStats(string containerId, CancellationToken cancellationToken)
    {
        var containerStat = await containerService.GetStats(containerId, cancellationToken);
        return containerStat ?? new ContainerStatResult(CpuUsage: 0, MemoryLimit: 0, MemoryCache: 0, MemoryActive: 0, RxBytes: 0, TxBytes: 0 );
    }

    private async Task<DaemonEventResult?> GetImageEvent(EventMessage @event, CancellationToken cancellationToken)
    {
        if (!IsImageLifeCycleChanged(@event.Action)) 
        {
            return null; 
        }

        if (@event.Action == "delete")
        {
            return new DaemonImageResult
            {
                Action = @event.Action,
                ImageId = @event.Actor.ID,
                Image = null
            };
        }

        return null;

        //var imageResult = await imageService.GetAsync(@event.Actor.ID, cancellationToken);
        //if (!imageResult.IsSuccess(out var image))
        //{
        //    return null;
        //}

        //return new DaemonImageResult
        //{
        //    Action = @event.Action,
        //    ImageId = @event.Actor.ID,
        //    Image = image.Map()
        //};
    }

    private static bool IsImageLifeCycleChanged(string action) => action switch
    {
        "import" or "load" or "push" or "save" or "tag" or "untag" or "prune" => false,
        _ => true
    };

    private static bool IsContainerOffline(string action) => action switch
    {
        "stop" or "pause" or "destroy" or "create" => true,
        _ => false
    };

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

    #region Hosted Service
    public Task StartAsync(CancellationToken cancellationToken)
    {
        lock (@lock)
        {
            producerTask ??= Task.Run(() => ProduceEvents(cancellationToken), cancellationToken);
        }
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }
    #endregion
}

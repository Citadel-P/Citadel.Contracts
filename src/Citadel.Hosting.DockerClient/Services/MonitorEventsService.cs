using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading.Channels;
using Hosting.Common;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Containers;
using Hosting.DockerClient.Models.Platforms;
using Hosting.DockerClient.Serializer;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Hosting.DockerClient.Services;

public interface IMonitorEventsService
{
    IAsyncEnumerable<DaemonEventResult> StreamEvents(CancellationToken cancellationToken);
}

internal class MonitorEventsService(
    IDockerClient dockerClient,
    ICacheService cacheService,
    IImageService imageService,
    IVolumeService volumeService,
    INetworkService networkService,
    IContainerService containerService,
    IStreamService streamUtilService,
    ILogger<MonitorEventsService> logger) : IMonitorEventsService, IHostedService
{
    private static readonly TimeSpan ReconnectDelay = TimeSpan.FromSeconds(10);
    private readonly Channel<EventMessage> channel = Channel.CreateBounded<EventMessage>(Helpers.ChannelDefaultOptions());
    private readonly Lock @lock = new();
    private CancellationTokenSource? cts;
    private Task? producerTask;

    private async Task ProduceEvents(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var stream = dockerClient.SystemEvents(null, null, null, cancellationToken);
                    var events = streamUtilService.MonitorStreamForMessagesAsync<EventMessage>(
                        stream,
                        MonitorEventsJsonContext.Default.EventMessage,
                        cancellationToken);

                    await foreach (var ev in events.WithCancellation(cancellationToken))
                    {
                        if (!channel.Writer.TryWrite(ev))
                            await channel.Writer.WriteAsync(ev, cancellationToken).ConfigureAwait(false);
                    }

                    logger.LogWarning(
                        "Docker daemon event stream completed; reconnecting in {Delay}.",
                        ReconnectDelay);
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogWarning(
                        ex,
                        "Docker daemon event stream failed; reconnecting in {Delay}.",
                        ReconnectDelay);
                }

                await Task.Delay(ReconnectDelay, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        finally
        {
            channel.Writer.TryComplete();
        }
    }

    public async IAsyncEnumerable<DaemonEventResult> StreamEvents([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var ev in channel.Reader.ReadAllAsync(cancellationToken))
        {
            var result = await GetEventAsync(ev, cancellationToken).ConfigureAwait(false);
            if (result != null)
            {
                yield return result;
            }
        }
    }

    internal async Task<DaemonEventResult?> GetEventAsync(EventMessage message, CancellationToken cancellationToken)
    {
        return message?.Type switch
        {
            EventMessageType.Container => await GetContainerEvent(message, cancellationToken),
            EventMessageType.Image => await GetImageEvent(message, cancellationToken),
            EventMessageType.Volume => await GetVolumeEvent(message, cancellationToken),
            EventMessageType.Network => await GetNetworkEvent(message, cancellationToken),
            EventMessageType.Service or
            EventMessageType.Node or
            EventMessageType.Secret or
            EventMessageType.Config or
            EventMessageType.Builder => GetResourceEvent(message),
            _ => null,
        };
    }

    private static DaemonResourceResult GetResourceEvent(EventMessage message) => new()
    {
        Type = message.Type!.Value,
        Action = message.Action,
        ResourceId = message.Actor?.ID ?? string.Empty,
        Scope = message.Scope ?? EventMessageScope.Local
    };

    private async Task<DaemonEventResult?> GetContainerEvent(EventMessage @event, CancellationToken cancellationToken)
    {
        if (@event.Action.StartsWith("exec_", StringComparison.Ordinal) || @event.Action == "kill" || @event.Action == "stop")
            return null;

        if (@event.Action == "destroy")
        {
            cacheService.Remove(@event.Actor.ID);
            return new DaemonContainerResult
            {
                Action = "destroy",
                ContainerId = @event.Actor.ID,
                Container = new ContainerResult(Id: @event.Actor.ID, ContainerStat: ContainerStatResult.Empty),
                Scope = @event.Scope ?? EventMessageScope.Local
            };
        }

        var containerStat = IsContainerOffline(@event.Action)
            ? ContainerStatResult.Empty
            : await GetContainerStats(@event.Actor.ID, cancellationToken).ConfigureAwait(false);

        ContainerResult? container = null;
        var filters = new Dictionary<string, List<string>> { ["id"] = [@event.Actor.ID] };
        var filterJson = JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString);

        var list = await dockerClient.ContainerList(true, null, null, filterJson, cancellationToken).ConfigureAwait(false);

        if (list != null && list.Count > 0)
        {
            var summary = list.ElementAt(0);
            summary.State = MapActionToState(@event.Action, summary.State ?? ContainerSummaryState.Exited);

            container = ContainerMappers.Map(summary);
            if (string.IsNullOrWhiteSpace(container.ImageID))
            {
                var inspectResult = await containerService.InspectAsync(@event.Actor.ID, cancellationToken)
                    .ConfigureAwait(false);
                if (inspectResult.IsSuccess(out var inspection) && !string.IsNullOrWhiteSpace(inspection.Image))
                {
                    container = container with { ImageID = inspection.Image };
                }
            }
        }

        // Event attributes preserve Swarm ownership even if the container list races with removal.
        container = (container ?? new ContainerResult(Id: @event.Actor.ID, ContainerStat: containerStat)) with
        {
            IsSwarmTask = container?.IsSwarmTask == true || ContainerMappers.IsSwarmTask(@event.Actor?.Attributes)
        };

        return new DaemonContainerResult
        {
            Action = @event.Action,
            ContainerId = @event.Actor.ID,
            Container = container,
            Scope = @event.Scope ?? EventMessageScope.Local
        };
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
                Image = null,
                Scope = @event.Scope ?? EventMessageScope.Local
            };
        }

        if (@event.Action == "create" || @event.Action == "pull")
        {
            var imageResult = await imageService.GetAsync(@event.Actor.ID, cancellationToken);
            if (!imageResult.IsSuccess(out var image))
            {
                return null;
            }

            return new DaemonImageResult
            {
                Action = @event.Action,
                ImageId = @event.Actor.ID,
                Image = image.Map(),
                Scope = @event.Scope ?? EventMessageScope.Local
            };
        }
        return null;
    }

    private async Task<DaemonEventResult?> GetVolumeEvent(EventMessage @event, CancellationToken cancellationToken)
    {
        if (@event.Action == "destroy")
        {
            return new DaemonVolumeResult
            {
                Action = @event.Action,
                VolumeId = @event.Actor.ID,
                Volume = null,
                Scope = @event.Scope ?? EventMessageScope.Local
            };
        }

        if (@event.Action == "create")
        {
            var volumeResult = await volumeService.GetAsync(@event.Actor.ID, cancellationToken);
            if (!volumeResult.IsSuccess(out var volume))
            {
                return null;
            }

            return new DaemonVolumeResult
            {
                Action = @event.Action,
                VolumeId = @event.Actor.ID,
                Volume = volume,
                Scope = @event.Scope ?? EventMessageScope.Local
            };
        }
        return null;
    }

    private async Task<DaemonEventResult?> GetNetworkEvent(EventMessage @event, CancellationToken cancellationToken)
    {
        if (@event.Action == "destroy")
        {
            return new DaemonNetworkResult
            {
                Action = @event.Action,
                NetworkId = @event.Actor.ID,
                Network = null,
                Scope = @event.Scope ?? EventMessageScope.Local
            };
        }

        if (@event.Action == "create")
        {
            var networkResult = await networkService.GetAsync(@event.Actor.ID, cancellationToken);
            if (!networkResult.IsSuccess(out var network))
            {
                return @event.Scope == EventMessageScope.Swarm
                    ? GetResourceEvent(@event)
                    : null;
            }

            return new DaemonNetworkResult
            {
                Action = @event.Action,
                NetworkId = @event.Actor.ID,
                Network = network,
                Scope = @event.Scope ?? EventMessageScope.Local
            };
        }
        return @event.Scope == EventMessageScope.Swarm
            ? GetResourceEvent(@event)
            : null;
    }

    private static ContainerSummaryState MapActionToState(string action, ContainerSummaryState currentState)
    {
        return action switch
        {
            "start" or "unpause" => ContainerSummaryState.Running,
            "die"=> ContainerSummaryState.Exited, //"stop" or "die" or "kill"
            "pause" => ContainerSummaryState.Paused,
            "create" => ContainerSummaryState.Created,
            _ => currentState // If we don't know the action, trust the API
        };
    }

    private async Task<ContainerStatResult> GetContainerStats(string containerId, CancellationToken cancellationToken)
    {
        var containerStat = await containerService.GetStats(containerId, cancellationToken);
        return containerStat ?? ContainerStatResult.Empty;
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
        using (@lock.EnterScope())
        {
            if (producerTask is { IsCompleted: false })
            {
                return Task.CompletedTask;
            }
            cts?.Dispose();
            cts = new CancellationTokenSource();
            producerTask = Task.Run(() => ProduceEvents(cts.Token), CancellationToken.None);
        }
        return Task.CompletedTask;
    }

    public async Task StopAsync(CancellationToken cancellationToken)
    {
        Task? taskToAwait = null;
        CancellationTokenSource? cancellationToDispose = null;
        using (@lock.EnterScope())
        {
            if (cts is not null)
            {
                try { cts.Cancel(); } catch { }
                cancellationToDispose = cts;
                cts = null;
            }
            taskToAwait = producerTask;
            producerTask = null;
        }

        try
        {
            if (taskToAwait is not null)
            {
                try
                {
                    await taskToAwait.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    _ = ObserveCompletionAsync(taskToAwait);
                }
            }
        }
        finally
        {
            cancellationToDispose?.Dispose();
        }

        channel.Writer.TryComplete();
    }

    private static async Task ObserveCompletionAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch
        {
        }
    }
    #endregion
}

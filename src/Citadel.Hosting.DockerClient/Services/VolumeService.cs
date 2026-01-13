using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Volumes;
using Hosting.DockerClient.Serializer;
using LightResults;
using Refit;
using System.Text.Json;

namespace Hosting.DockerClient.Services;

public interface IVolumeService
{
    Task<Result<VolumeResult>> GetAsync(string volumeId, CancellationToken cancellationToken);
    Task<Result<ListVolumesResult>> ListAsync(ListVolumesCommand command, CancellationToken cancellationToken);
    Task<Result<VolumeResult>> CreateAsync(CreateVolumeCommand command, CancellationToken cancellationToken);
    Task<Result<VolumeResult>> InspectAsync(string name, CancellationToken cancellationToken);
    Task<Result<DeleteVolumeResult>> DeleteAsync(DeleteVolumeCommand command, CancellationToken cancellationToken);
}

internal class VolumeService(IDockerClient dockerClient) : IVolumeService
{
    public async Task<Result<VolumeResult>> GetAsync(string volumeId, CancellationToken cancellationToken)
    {
        try
        {
            var filters = new Dictionary<string, List<string>>()
            {
                ["name"] = [volumeId]
            };

            var volume = (await dockerClient.VolumeList(JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString), cancellationToken: cancellationToken)).Volumes.FirstOrDefault();
            var dataUsage = await dockerClient.SystemDataUsage([Anonymous.Volume], cancellationToken);

            var v = dataUsage.Volumes.FirstOrDefault(s => s.Name == volumeId);

            if (volume == null)
            {
                return Result.Failure<VolumeResult>(new NotFoundError($"Volume with ID {volumeId} not found."));
            }

            return volume.Map(dataUsage.Volumes.FirstOrDefault(s => s.Name == volumeId)?.UsageData);
        }
        catch (ApiException ex)
        {
            return ex.ToError<VolumeResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<VolumeResult>(new InternalServerError(ex.Message));
        }
    }

    public async Task<Result<ListVolumesResult>> ListAsync(ListVolumesCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var volumesTask = GetVolumes(command, cancellationToken);
            var usageTask = dockerClient.SystemDataUsage([Anonymous.Volume], cancellationToken);

            var volumes = await volumesTask;
            var usage = await usageTask;

            var usageMap = usage.Volumes?.ToDictionary(v => v.Name) ?? [];

            var mappedVolumes = new List<VolumeResult>(volumes.Count);

            foreach (var volume in volumes)
            {
                usageMap.TryGetValue(volume.Name, out var v);
                mappedVolumes.Add(volume.Map(v?.UsageData));
            }

            return new ListVolumesResult (Volumes: mappedVolumes);
        }
        catch (ApiException ex)
        {
            return ex.ToError<ListVolumesResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<ListVolumesResult>(ex.Message);
        }
    }
    
    public async Task<Result<VolumeResult>> CreateAsync(CreateVolumeCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var args = new VolumeCreateOptions()
            {
                Name = command.Name,
                Driver = command.Driver,
                Labels = command.Labels,
                DriverOpts = command.DriverOpts,
            };
            var volume = await dockerClient.VolumeCreate(args, cancellationToken);
            return volume.Map();
        }
        catch (ApiException ex)
        {
            return ex.ToError<VolumeResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<VolumeResult>(ex.Message);
        }
    }

    public async Task<Result<VolumeResult>> InspectAsync(string name, CancellationToken cancellationToken)
    {
        try
        {
            var filters = new Dictionary<string, IDictionary<string, bool>>
            {
                ["volume"] = new Dictionary<string, bool>
                {
                    [name] = true
                }
            };
            var inspectTask = dockerClient.VolumeInspect(name, cancellationToken: cancellationToken);
            var containerTask = dockerClient.ContainerList(all: true, limit: null, size: null, filters: JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringIDictionaryStringBoolean), cancellationToken: cancellationToken);
            var usageTask = dockerClient.SystemDataUsage([Anonymous.Volume], cancellationToken);

            var inspect = await inspectTask;
            var containers = await containerTask;
            var usage = await usageTask;

            var usageData = usage.Volumes.FirstOrDefault(s => s.Name == name)?.UsageData;

            List<ContainerVolume> containerList = new(containers.Count);
            foreach (var container in containers)
            {
                containerList.Add(new ContainerVolume(
                    Id: container.Id,
                    Name: container.Names?.ElementAt(0) ?? "",
                    State: container.State ?? ContainerSummaryState.Exited,
                    Image: container.Image,
                    ImageId: container.ImageID,
                    Networks: container.NetworkSettings.Networks.ToDictionary(n => n.Key, n => string.IsNullOrEmpty(n.Value.NetworkID) ? n.Key : n.Value.NetworkID),
                    Ports: container.Ports?.Map() ?? []
                    ));
            }

            return inspect.Map(usageData: usageData, containers: containerList);
        }
        catch (ApiException ex)
        {
            return ex.ToError<VolumeResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<VolumeResult>(ex.Message);
        }
    }

    public async Task<Result<DeleteVolumeResult>> DeleteAsync(DeleteVolumeCommand command, CancellationToken cancellationToken)
    {
        try
        {
            if (command.Names.Length == 1)
            {
                await dockerClient.VolumeDelete(command.Names[0], command.Force, cancellationToken);
            }
            else
            {
                await Parallel.ForEachAsync(command.Names, new ParallelOptions() { CancellationToken = cancellationToken, MaxDegreeOfParallelism = 4 }, async (id, ct) =>
                {
                    await dockerClient.VolumeDelete(id, command.Force, cancellationToken: ct);
                });
            }

            return new DeleteVolumeResult();
        }
        catch (ApiException ex)
        {
            return ex.ToError<DeleteVolumeResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<DeleteVolumeResult>(ex.Message);
        }
    }

    private async Task<bool> IsVolumeInUse(string volumeName, CancellationToken cancellationToken)
    {
        var filters = new Dictionary<string, List<string>>()
        {
            ["dangling"] = ["false"],
            ["name"] = [volumeName]
        };

        var dangling = await dockerClient.VolumeList(JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString), cancellationToken: cancellationToken);
        return dangling.Volumes.Count != 0;
    }

    private async Task<ICollection<Volume>> GetVolumes(ListVolumesCommand command, CancellationToken cancellationToken)
    {
        Dictionary<string, List<string>> filters = [];
        if (command.Dangling.HasValue)
        {
            filters["dangling"] = [command.Dangling.Value.ToString().ToLower()];
        }
        if (!string.IsNullOrEmpty(command.Driver))
        {
            filters["driver"] = [command.Driver];
        }
        if (!string.IsNullOrEmpty(command.Name))
        {
            filters["name"] = [command.Name];
        }

        var searchQuery = filters.Count > 0
            ? JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString)
            : null;

        var response = await dockerClient.VolumeList(searchQuery, cancellationToken);
        return response.Volumes;
    }
}

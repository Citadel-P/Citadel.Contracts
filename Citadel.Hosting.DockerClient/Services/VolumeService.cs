using System.Text.Json;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Volumes;
using Hosting.DockerClient.Serializer;
using LightResults;
using Refit;

namespace Hosting.DockerClient.Services;

public interface IVolumeService
{
    Task<Result<ListVolumesResult>> ListAsync(ListVolumesCommand command, CancellationToken cancellationToken);
    Task<Result<VolumeResult>> CreateAsync(CreateVolumeCommand command, CancellationToken cancellationToken);
    Task<Result<VolumeResult>> InspectAsync(string name, CancellationToken cancellationToken);
    Task<Result<DeleteVolumeResult>> DeleteAsync(DeleteVolumeCommand command, CancellationToken cancellationToken);
}

internal class VolumeService(IDockerClient dockerClient) : IVolumeService
{
    public async Task<Result<ListVolumesResult>> ListAsync(ListVolumesCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var volumes = await GetVolumes(command, cancellationToken);
            var usage = await dockerClient.SystemDataUsage([Anonymous.Volume], cancellationToken);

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
            var response = await dockerClient.VolumeInspect(name, cancellationToken: cancellationToken);
            var inUse = await IsVolumeInUse(name, cancellationToken);
            return response.Map() with { InUse = inUse };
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

using Hosting.Common.ErrorTypes;
using Hosting.DockerClient.Extensions;
using Hosting.DockerClient.Mappers;
using Hosting.DockerClient.Models.Networks;
using Hosting.DockerClient.Serializer;
using LightResults;
using Refit;
using System.Text.Json;

namespace Hosting.DockerClient.Services;

public interface INetworkService
{
    Task<Result<NetworkResult>> GetAsync(string networkId, CancellationToken cancellationToken);
    Task<Result<IEnumerable<NetworkResult>>> ListAsync(ListNetworksCommand command, CancellationToken cancellationToken);
    Task<Result<CreateNetworkResult>> CreateAsync(CreateNetworkCommand command, CancellationToken cancellationToken);
    Task<Result<InspectNetworkResult>> InspectAsync(string id, CancellationToken cancellationToken);
    Task<Result<DeleteNetworkResult>> DeleteAsync(DeleteNetworkCommand command, CancellationToken cancellationToken);
}

internal class NetworkService(IDockerClient dockerClient) : INetworkService
{

    public async Task<Result<NetworkResult>> GetAsync(string networkId, CancellationToken cancellationToken)
    {
        var network = (await GetNetworks(new ListNetworksCommand() { Id = networkId }, cancellationToken)).FirstOrDefault();
        if (network == null)
        {
            return Result.Failure<NetworkResult>(new NotFoundError($"Network with ID {networkId} not found."));
        }

        return network.Map();
    }

    public async Task<Result<IEnumerable<NetworkResult>>> ListAsync(ListNetworksCommand command, CancellationToken cancellationToken)
    {
        try
        {
            var networks = await GetNetworks(command, cancellationToken);
            var mappedNetworks = networks.Map().OrderByDescending(c => c.CreatedAt).ToArray();

            await UpdateNetworkUsageStatus(mappedNetworks, cancellationToken);
            return mappedNetworks;
        }
        catch (ApiException ex)
        {
            return ex.ToError<IEnumerable<NetworkResult>>();
        }
        catch (Exception ex)
        {
            return Result.Failure<IEnumerable<NetworkResult>>(ex.Message);
        }
    }

    public async Task<Result<CreateNetworkResult>> CreateAsync(CreateNetworkCommand command, CancellationToken cancellationToken)
    {
        try
        {
            NetworkCreateRequest request = new()
            {
                Name = command.Name,
                Driver = command.Driver,
                Scope = command.Scope,
                Internal = command.Internal,
                Attachable = command.Attachable,
                Ingress = command.Ingress,
                EnableIPv6 = command.EnableIPv6,
                EnableIPv4 = command.EnableIPv4,
                ConfigOnly = command.ConfigOnly,
                ConfigFrom = command.ConfigFrom != null ? new ConfigReference() { Network = command.ConfigFrom.NetworkName } : null,
                IPAM = command.Ipam is null ? null : new IPAM
                {
                    Driver = command.Ipam.Driver,
                    Config = [.. command.Ipam.Config
                        .Where(c => !(string.IsNullOrEmpty(c.Gateway) && string.IsNullOrEmpty(c.IPRange) && string.IsNullOrEmpty(c.Subnet)))
                        .Select(config => new IPAMConfig()
                        {
                            Gateway = string.IsNullOrEmpty(config.Gateway) ? null : config.Gateway,
                            IPRange = string.IsNullOrEmpty(config.IPRange) ? null : config.IPRange,
                            Subnet = string.IsNullOrEmpty(config.Subnet) ? null : config.Subnet
                        })]
                },
                Options = command.Options?.ToDictionary() ?? [],
                Labels = command.Labels?.ToDictionary() ?? []
            };

            var network = await dockerClient.NetworkCreate(request, cancellationToken);
            return new CreateNetworkResult
            (
                Id: network.Id
            );
        }
        catch (ApiException ex)
        {
            return ex.ToError<CreateNetworkResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<CreateNetworkResult>(new InternalServerError(ex.Message));
        }
    }

    public async Task<Result<DeleteNetworkResult>> DeleteAsync(DeleteNetworkCommand command, CancellationToken cancellationToken)
    {
        try
        {
            if (command.Ids.Count == 1)
            {
                await dockerClient.NetworkDelete(command.Ids[0], cancellationToken);
            }
            else
            {
                await Parallel.ForEachAsync(command.Ids, new ParallelOptions() { CancellationToken = cancellationToken, MaxDegreeOfParallelism = 4 }, async (id, ct) =>
                {
                    await dockerClient.NetworkDelete(id, cancellationToken: ct);
                });
            }

            return new DeleteNetworkResult();
        }
        catch (ApiException ex)
        {
            return ex.ToError<DeleteNetworkResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<DeleteNetworkResult>(ex.Message);
        }
    }

    public async Task<Result<InspectNetworkResult>> InspectAsync(string id, CancellationToken cancellationToken)
    {
        try
        {
            var response = await dockerClient.NetworkInspect(id, null, null, cancellationToken: cancellationToken);
            return response.MapInspect();
        }
        catch (ApiException ex)
        {
            return ex.ToError<InspectNetworkResult>();
        }
        catch (Exception ex)
        {
            return Result.Failure<InspectNetworkResult>(ex.Message);
        }
    }

    private async Task UpdateNetworkUsageStatus(NetworkResult[] networkMessages, CancellationToken cancellationToken)
    {
        var parallelOptions = new ParallelOptions()
        {
            MaxDegreeOfParallelism = 4,
            CancellationToken = cancellationToken
        };
        await Parallel.ForEachAsync(networkMessages, parallelOptions, async (network, ct) =>
        {
            var result = await dockerClient.NetworkInspect(network.Id, null, null, cancellationToken: ct);
            network.InUse = result.Containers.Any();
        });
    }

    private async Task<ICollection<Network>> GetNetworks(ListNetworksCommand query, CancellationToken cancellationToken)
    {
        Dictionary<string, List<string>> filters = [];
        if (query.Dangling.HasValue)
        {
            filters["dangling"] = [query.Dangling.Value.ToString().ToLower()];
        }
        if (!string.IsNullOrEmpty(query.Driver))
        {
            filters["driver"] = [query.Driver];
        }
        if (!string.IsNullOrEmpty(query.Id))
        {
            filters["id"] = [query.Id];
        }
        if (!string.IsNullOrEmpty(query.Name))
        {
            filters["name"] = [query.Name];
        }

        var searchQuery = (filters != null && filters?.Count > 0)
            ? JsonSerializer.Serialize(filters, FilterJsonContext.Default.DictionaryStringListString)
            : null;

        return await dockerClient.NetworkList(searchQuery, cancellationToken);
    }
}

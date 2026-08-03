using System.Text.Json;
using System.Net;

namespace Hosting.DockerClient.Services;

internal sealed class DockerApiVersionHandler(DockerApiVersionState versionState) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var requestUri = request.RequestUri
            ?? throw new InvalidOperationException("Docker request URI is missing.");

        if (IsVersionEndpoint(requestUri.AbsolutePath))
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        var version = await versionState.GetOrCreateAsync(
            ct => NegotiateAsync(requestUri, ct),
            cancellationToken).ConfigureAwait(false);

        request.RequestUri = AddVersionPrefix(requestUri, version.NegotiatedVersion);
        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.BadRequest)
            versionState.Invalidate();

        return response;
    }

    private async Task<DockerApiVersionInfo> NegotiateAsync(
        Uri requestUri,
        CancellationToken cancellationToken)
    {
        var versionUri = new UriBuilder(requestUri)
        {
            Path = "/version",
            Query = string.Empty,
            Fragment = string.Empty
        }.Uri;

        using var request = new HttpRequestMessage(HttpMethod.Get, versionUri);
        using var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();

        await using var content = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var document = await JsonDocument.ParseAsync(content, cancellationToken: cancellationToken).ConfigureAwait(false);
        var root = document.RootElement;
        var daemonMaximum = GetString(root, "ApiVersion");
        var daemonMinimum = GetString(root, "MinAPIVersion");

        if (!DockerApiVersion.TryNegotiate(daemonMaximum, daemonMinimum, out var negotiated))
        {
            throw new HttpRequestException(
                $"Docker Engine API range {daemonMinimum ?? "unknown"}-{daemonMaximum ?? "unknown"} is not compatible with Citadel's supported range {DockerApiVersion.MinimumSupported}-{DockerApiVersion.MaximumSupported}.");
        }

        return new DockerApiVersionInfo(negotiated, daemonMinimum ?? string.Empty);
    }

    private static string? GetString(JsonElement root, string propertyName)
        => root.TryGetProperty(propertyName, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static bool IsVersionEndpoint(string path)
        => path.Equals("/version", StringComparison.OrdinalIgnoreCase);

    private static Uri AddVersionPrefix(Uri requestUri, string version)
    {
        if (requestUri.AbsolutePath.StartsWith("/v1.", StringComparison.OrdinalIgnoreCase))
            return requestUri;

        return new UriBuilder(requestUri)
        {
            Path = $"/v{version}{requestUri.AbsolutePath}"
        }.Uri;
    }
}

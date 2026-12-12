using System;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>
/// Resolves manifest URLs and retrieves the corresponding manifests for launch verification and downloads.
/// </summary>
internal sealed class RemoteManifestService : IRemoteManifestService
{
    private readonly ILauncherApiClient apiClient;

    public RemoteManifestService(ILauncherApiClient apiClient)
    {
        this.apiClient = apiClient;
    }

    /// <inheritdoc />
    public async Task<RemoteManifest> GetRequiredManifestAsync(
        string version,
        string basis,
        string patchUrlGroup,
        CancellationToken cancellationToken = default)
    {
        var url = await apiClient.GetManifestUrlAsync(
            version,
            basis,
            patchUrlGroup,
            cancellationToken).ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(url.Url))
        {
            throw new InvalidOperationException("Remote manifest URL is empty.");
        }

        return await FetchManifestAsync(
            url.Url,
            patchUrlGroup,
            cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<RemoteManifest?> GetOptionalManifestAsync(
        string version,
        string basis,
        string patchUrlGroup,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var url = await apiClient.GetManifestUrlAsync(
                version,
                basis,
                patchUrlGroup,
                cancellationToken).ConfigureAwait(false);

            if (string.IsNullOrWhiteSpace(url.Url))
            {
                return null;
            }

            return await FetchManifestAsync(
                url.Url,
                patchUrlGroup,
                cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // 豁免：manifest 拉取失败按上游语义 fail-open（返回 null 继续），
            // 上层已有独立的错误上报通道。
            System.Diagnostics.Debug.WriteLine(
                $"RemoteManifest: fetch failed: {ex.Message}");
            return null;
        }
    }

    private async Task<RemoteManifest> FetchManifestAsync(
        string manifestUrl,
        string patchUrlGroup,
        CancellationToken cancellationToken)
    {
        try
        {
            return await apiClient.GetRemoteManifestAsync(
                manifestUrl,
                cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException exception)
            when (exception.StatusCode == HttpStatusCode.NotFound
                && patchUrlGroup == PatchUrlGroups.Cafe)
        {
            var officialUrl = apiClient.RestoreOfficialPackageUrl(manifestUrl);
            if (string.Equals(officialUrl, manifestUrl, StringComparison.Ordinal))
            {
                throw;
            }

            return await apiClient.GetRemoteManifestAsync(
                officialUrl,
                cancellationToken).ConfigureAwait(false);
        }
    }
}

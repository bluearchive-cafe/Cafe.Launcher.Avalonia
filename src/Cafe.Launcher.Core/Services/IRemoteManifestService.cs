using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>Shares the two-phase remote manifest fetch between launch verification and download planning.</summary>
public interface IRemoteManifestService
{
    /// <summary>Fetches the required manifest, propagating missing URLs, request failures, and cancellation.</summary>
    Task<RemoteManifest> GetRequiredManifestAsync(
        string version, string basis, string patchUrlGroup, CancellationToken cancellationToken = default);

    /// <summary>Fetches a best-effort manifest, returning null on missing URLs or request failures and propagating cancellation.</summary>
    Task<RemoteManifest?> GetOptionalManifestAsync(
        string version, string basis, string patchUrlGroup, CancellationToken cancellationToken = default);
}

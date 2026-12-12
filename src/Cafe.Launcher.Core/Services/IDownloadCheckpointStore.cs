using System.Threading;
using System.Threading.Tasks;
using Cafe.Launcher.Core.Models;

namespace Cafe.Launcher.Core.Services;

/// <summary>Single checkpoint shared by the download, repair and uninstall workflows.</summary>
public interface IDownloadCheckpointStore
{
    Task<DownloadTaskState?> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(DownloadTaskState state, CancellationToken cancellationToken = default);
    void Clear();
}

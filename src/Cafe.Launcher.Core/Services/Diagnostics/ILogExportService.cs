using System.Threading;
using System.Threading.Tasks;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// Creates a ZIP archive containing log files, a system-info summary, and — when the caller
/// opts in — crash reports and launcher user data, for offline diagnostic review.
/// </summary>
public interface ILogExportService
{
    /// <summary>
    /// Log title of every diagnostic the log export feature writes, shared with the export
    /// dialog so both halves of the feature tag their entries identically.
    /// </summary>
    public const string LogTitle = "LogExport";

    /// <summary>Default directory offered to the user when exporting logs.</summary>
    string DefaultExportDirectory { get; }

    /// <summary>
    /// Exports the items selected by <paramref name="options"/> to a timestamped ZIP in
    /// <paramref name="destinationDirectory"/>. Returns the created ZIP path.
    /// </summary>
    Task<string> ExportAsync(
        string destinationDirectory,
        LogExportOptions options,
        CancellationToken ct = default);

    /// <summary>
    /// Gets whether the log files hold at least one entry inside the window
    /// <paramref name="options"/> resolves to.
    /// </summary>
    Task<bool> HasLogEntriesAsync(
        LogExportOptions options,
        CancellationToken ct = default);
}

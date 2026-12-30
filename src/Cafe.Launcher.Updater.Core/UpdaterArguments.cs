using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Cafe.Launcher.Updater.Core;

/// <summary>
/// 启动器与更新助手共用的私有命令行协议参数，包含父进程退出后在磁盘上替换启动器所需的全部信息。
/// 解析采用严格模式，确保格式错误或协议不兼容的调用绝不会误将错误更新包应用到错误目录。
/// </summary>
/// <remarks>
/// 主程序构造此记录并调用 <see cref="ToArgumentArray"/> 生成参数，使选项名、模式值、序列化与解析归于单一出处。
/// </remarks>
public sealed record UpdaterArguments(
    UpdateApplyMode Mode,
    string PackagePath,
    string InstallDirectory,
    string ExecutableName,
    int ParentProcessId,
    string ExpectedSha256,
    string LogPath)
{
    public const string ApplyCommand = "apply";
    public const string ProtocolVersionOption = "--protocol-version";
    public const int CurrentProtocolVersion = 1;
    public const string ModeOption = "--mode";
    public const string PackageOption = "--package";
    public const string InstallDirOption = "--install-dir";
    public const string ExeOption = "--exe";
    public const string ParentPidOption = "--parent-pid";
    public const string Sha256Option = "--sha256";
    public const string LogOption = "--log";

    private const string InstallerMode = "installer";
    private const string PortableMode = "portable";
    private const string AppImageMode = "appimage";

    private static readonly HashSet<string> KnownOptions = new(StringComparer.Ordinal)
    {
        ProtocolVersionOption,
        ModeOption,
        PackageOption,
        InstallDirOption,
        ExeOption,
        ParentPidOption,
        Sha256Option,
        LogOption
    };

    /// <summary>返回指定更新应用模式对应的命令行字符串值。</summary>
    public static string ModeName(UpdateApplyMode mode) => mode switch
    {
        UpdateApplyMode.Installer => InstallerMode,
        UpdateApplyMode.Portable => PortableMode,
        UpdateApplyMode.AppImage => AppImageMode,
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown update apply mode.")
    };

    /// <summary>按当前私有协议版本将命令参数序列化为命令行参数数组。</summary>
    public string[] ToArgumentArray() =>
    [
        ApplyCommand,
        ProtocolVersionOption, CurrentProtocolVersion.ToString(CultureInfo.InvariantCulture),
        ModeOption, ModeName(Mode),
        PackageOption, PackagePath,
        InstallDirOption, InstallDirectory,
        ExeOption, ExecutableName,
        ParentPidOption, ParentProcessId.ToString(CultureInfo.InvariantCulture),
        Sha256Option, ExpectedSha256,
        LogOption, LogPath
    ];

    /// <summary>严格解析更新助手命令行参数，并在失败时返回首个发现的错误说明。</summary>
    public static bool TryParse(string[] args, out UpdaterArguments? parsed, out string error)
    {
        parsed = null;
        error = "";
        if (args is null || args.Length == 0)
        {
            error = "No arguments were supplied.";
            return false;
        }

        if (!string.Equals(args[0], ApplyCommand, StringComparison.Ordinal))
        {
            error = $"Unknown command '{args[0]}'.";
            return false;
        }

        if ((args.Length - 1) % 2 != 0)
        {
            error = $"Option '{args[^1]}' is missing a value.";
            return false;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        for (var index = 1; index < args.Length; index += 2)
        {
            var option = args[index];
            if (!KnownOptions.Contains(option))
            {
                error = $"Unknown option '{option}'.";
                return false;
            }

            if (!values.TryAdd(option, args[index + 1]))
            {
                error = $"Option '{option}' is repeated.";
                return false;
            }
        }

        if (!TryGetRequired(values, ProtocolVersionOption, out var protocolVersionText, out error))
        {
            return false;
        }

        if (!int.TryParse(
                protocolVersionText,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var protocolVersion)
            || protocolVersion != CurrentProtocolVersion)
        {
            error = $"Unsupported updater protocol version '{protocolVersionText}'; expected '{CurrentProtocolVersion}'.";
            return false;
        }

        if (!TryGetRequired(values, ModeOption, out var modeText, out error)
            || !TryGetRequired(values, PackageOption, out var packagePath, out error)
            || !TryGetRequired(values, InstallDirOption, out var installDirectory, out error)
            || !TryGetRequired(values, ExeOption, out var executableName, out error)
            || !TryGetRequired(values, ParentPidOption, out var parentPidText, out error)
            || !TryGetRequired(values, Sha256Option, out var expectedSha256, out error)
            || !TryGetRequired(values, LogOption, out var logPath, out error))
        {
            return false;
        }

        UpdateApplyMode? parsedMode = modeText switch
        {
            InstallerMode => UpdateApplyMode.Installer,
            PortableMode => UpdateApplyMode.Portable,
            AppImageMode => UpdateApplyMode.AppImage,
            _ => null
        };
        if (parsedMode is not { } mode)
        {
            error = $"Unknown mode '{modeText}'.";
            return false;
        }

        if (!Path.IsPathFullyQualified(installDirectory))
        {
            error = $"Install directory '{installDirectory}' must be a fully qualified path.";
            return false;
        }

        if (!IsSingleSegmentFileName(executableName))
        {
            error = $"Executable name '{executableName}' must be a single file name without path separators.";
            return false;
        }

        if (!int.TryParse(parentPidText, NumberStyles.None, CultureInfo.InvariantCulture, out var parentProcessId)
            || parentProcessId <= 0)
        {
            error = "The parent process id is not a positive integer.";
            return false;
        }

        if (!PackageIntegrity.IsHexSha256(expectedSha256))
        {
            error = "The expected SHA-256 is not 64 hexadecimal characters.";
            return false;
        }

        parsed = new UpdaterArguments(
            mode,
            packagePath,
            installDirectory,
            executableName,
            parentProcessId,
            expectedSha256,
            logPath);
        return true;
    }

    private static bool IsSingleSegmentFileName(string name) =>
        !string.IsNullOrWhiteSpace(name)
        && name is not ("." or "..")
        && name.IndexOfAny(['/', '\\']) < 0
        && string.Equals(Path.GetFileName(name), name, StringComparison.Ordinal);

    private static bool TryGetRequired(
        IReadOnlyDictionary<string, string> values,
        string option,
        out string value,
        out string error)
    {
        if (values.TryGetValue(option, out var found) && !string.IsNullOrWhiteSpace(found))
        {
            value = found;
            error = "";
            return true;
        }

        value = "";
        error = $"Option '{option}' is required.";
        return false;
    }
}

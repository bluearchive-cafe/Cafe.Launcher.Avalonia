using System;

namespace Cafe.Launcher.Core.Services.GameRuntime;

/// <summary>运行器向启动过程注入兼容环境变量的方式。</summary>
public enum GameRuntimeEnvironmentStyle
{
    /// <summary>不注入兼容环境变量：游戏可执行文件直接作为宿主进程运行（Windows 原生）。</summary>
    Native,

    /// <summary>Wine：设置兼容前缀环境变量（WINEPREFIX）。</summary>
    Wine,

    /// <summary>UMU：设置 GAMEID、WINEPREFIX 以及可选的 PROTONPATH。</summary>
    Umu
}

/// <summary>
/// 单个运行环境的声明式描述。<see cref="GameRuntime"/> 模块统一负责所有规则
/// （定位、探测、环境变量、前缀与 Proton 决策），因此新增运行器只需补充规格定义，
/// 无需额外编写适配器类。
/// </summary>
public sealed record GameRunnerDefinition(
    string Id,
    bool IsSupportedPlatform,
    string RequiredPlatformName,
    string DisplayName,
    string? ExecutableName,
    string VersionArgument,
    GameRuntimeEnvironmentStyle EnvironmentStyle)
{
    /// <summary>Windows：直接运行游戏 PE 可执行文件，无需额外运行器或版本探测。</summary>
    public static GameRunnerDefinition Native { get; } = new(
        "native",
        OperatingSystem.IsWindows(),
        "Windows",
        "Native execution",
        ExecutableName: null,
        VersionArgument: "",
        GameRuntimeEnvironmentStyle.Native);

    /// <summary>Linux：通过 umu-run 提供标准化的 Proton 运行环境。</summary>
    public static GameRunnerDefinition Umu { get; } = new(
        "umu",
        OperatingSystem.IsLinux(),
        "Linux",
        "UMU",
        "umu-run",
        "--version",
        GameRuntimeEnvironmentStyle.Umu);

    /// <summary>Linux 回退方案：使用原生 Wine 以适配自定义环境或绕过 Proton 问题。</summary>
    public static GameRunnerDefinition Wine { get; } = new(
        "wine",
        OperatingSystem.IsLinux(),
        "Linux",
        "Wine",
        "wine",
        "--version",
        GameRuntimeEnvironmentStyle.Wine);
}

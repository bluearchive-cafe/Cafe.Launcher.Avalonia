namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>
/// 可能触发不可恢复故障的封闭边界集合。崩溃快照与日志仅记录映射后的固定标签，
/// 而不记录调用方自由传入的文本，避免未来调用点意外扩大外发信息范围。
/// </summary>
public enum CrashOrigin
{
    /// <summary>未处理异常逃逸出启动器会话入口点。</summary>
    Main,

    /// <summary>进程域报告的未处理异常。</summary>
    AppDomainUnhandledException,

    /// <summary>Avalonia 调度器报告的未处理异常。</summary>
    DispatcherUnhandledException,

    /// <summary>UI 创建之前诊断系统初始化失败。</summary>
    DiagnosticsInitialization
}

public static class CrashOriginExtensions
{
    /// <summary>返回崩溃来源对应的稳定快照与日志标签。</summary>
    public static string ToSourceLabel(this CrashOrigin origin) => origin switch
    {
        CrashOrigin.Main => "Main",
        CrashOrigin.AppDomainUnhandledException => "AppDomain.UnhandledException",
        CrashOrigin.DispatcherUnhandledException => "Dispatcher.UnhandledException",
        CrashOrigin.DiagnosticsInitialization => "DiagnosticsInitialization",
        _ => "Unknown"
    };
}

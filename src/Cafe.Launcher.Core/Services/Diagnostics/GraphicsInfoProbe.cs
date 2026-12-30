using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using Cafe.Launcher.Core.Services.GameRuntime;

namespace Cafe.Launcher.Core.Services.Diagnostics;

/// <summary>诊断导出在外部工具可用时记录的 GPU/Vulkan 摘要信息。</summary>
public sealed record GraphicsInfo(string? Vulkan, string? OpenGl);

/// <summary>
/// 诊断导出用的尽力式 GPU/Vulkan 探测：以较短超时运行 <c>vulkaninfo --summary</c> 与
/// <c>glxinfo -B</c>，仅保留关键摘要行。DXVK/Proton 问题高度依赖驱动与会话环境，
/// “实际响应的是哪个驱动”正是启动失败报告最常缺失的关键信息。
/// </summary>
/// <remarks>
/// <para>绝不会导致导出失败：工具缺失、非零退出码、超时或输出不可读时，对应半侧均返回
/// <see langword="null"/>；两侧均为 <see langword="null"/> 时整体探测结果为 <see langword="null"/>。</para>
/// <para>工具执行器可注入，以便在不依赖真实工具的情况下测试行过滤逻辑；
/// 工具缺失场景通过 <see cref="ExecutableLocator"/> 返回 <see langword="null"/> 覆盖。</para>
/// </remarks>
internal sealed class GraphicsInfoProbe
{
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(2);

    public const int MaxCharactersPerTool = 4096;

    private readonly Func<string, string, TimeSpan, string?> runTool;

    public GraphicsInfoProbe()
        : this(RunToolCapture)
    {
    }

    public GraphicsInfoProbe(Func<string, string, TimeSpan, string?> runTool)
    {
        ArgumentNullException.ThrowIfNull(runTool);
        this.runTool = runTool;
    }

    /// <summary>依次探测 Vulkan 与 OpenGL 工具；两者均无有效输出时返回 <see langword="null"/>。</summary>
    public GraphicsInfo? Probe()
    {
        var vulkan = Capture("vulkaninfo", "--summary", IsVulkanSummaryLine);
        var opengl = Capture("glxinfo", "-B", IsOpenGlLine);
        return vulkan is null && opengl is null ? null : new GraphicsInfo(vulkan, opengl);
    }

    private string? Capture(string tool, string arguments, Func<string, bool> keepLine)
    {
        string? output;
        try
        {
            output = runTool(tool, arguments, DefaultTimeout);
        }
        catch (Exception)
        {
            return null;
        }

        if (string.IsNullOrWhiteSpace(output))
        {
            return null;
        }

        List<string> kept = output
            .Split('\n')
            .Select(line => line.TrimEnd('\r'))
            .Where(keepLine)
            .ToList();
        if (kept.Count == 0)
        {
            return null;
        }

        var text = string.Join('\n', kept);
        return text.Length <= MaxCharactersPerTool ? text : text[..MaxCharactersPerTool];
    }

    private static bool IsVulkanSummaryLine(string line) =>
        line.Contains("deviceName", StringComparison.OrdinalIgnoreCase)
        || line.Contains("driverName", StringComparison.OrdinalIgnoreCase)
        || line.Contains("driverInfo", StringComparison.OrdinalIgnoreCase)
        || line.Contains("apiVersion", StringComparison.OrdinalIgnoreCase)
        || line.Contains("GPU", StringComparison.Ordinal);

    private static bool IsOpenGlLine(string line) =>
        line.StartsWith("OpenGL ", StringComparison.OrdinalIgnoreCase);

    private static string? RunToolCapture(string tool, string arguments, TimeSpan timeout)
    {
        var executable = ExecutableLocator.FindInPath(tool);
        if (executable is null)
        {
            return null;
        }

        var startInfo = new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        startInfo.ArgumentList.Add(arguments);

        Process? process;
        try
        {
            process = Process.Start(startInfo);
        }
        catch (Exception exception)
            when (exception is InvalidOperationException or Win32Exception or PlatformNotSupportedException)
        {
            return null;
        }

        if (process is null)
        {
            return null;
        }

        using (process)
        {
            // 在等待进程退出的同时并发排空标准输出与标准错误管道，防止驱动输出过多导致死锁。
            var output = process.StandardOutput.ReadToEndAsync();
            _ = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit((int)timeout.TotalMilliseconds))
            {
                TryKill(process);
                return null;
            }

            try
            {
                if (process.ExitCode != 0)
                {
                    return null;
                }

                return output.WaitAsync(TimeSpan.FromMilliseconds(500)).GetAwaiter().GetResult();
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    private static void TryKill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
            // 尽力清理：探测失败只返回空结果，不中断诊断导出。
        }
    }
}

namespace Cafe.Launcher.Tests;

/// <summary>
/// 串行化通过 <see cref="Cafe.Launcher.UI.Services.LocalizationService.SetLanguage"/>
/// 修改进程级区域性设置的测试。
/// </summary>
[CollectionDefinition(nameof(LocalizationServiceTestIsolation), DisableParallelization = true)]
public sealed class LocalizationServiceTestIsolation;

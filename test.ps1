param(
    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Debug',
    # 跑哪一套：All（默认，两套都跑）/ Unit / Headless。分套用于本地快速迭代，
    # 提交前的完整验证仍然是一条命令（默认即全量）。
    [ValidateSet('All', 'Unit', 'Headless')]
    [string]$Suite = 'All',
    # xUnit 原生筛选：完整限定类名或方法名，支持首尾 * 通配符。
    # 多个类名可用逗号分隔（转换为 MTP 原生重复 --filter-class 参数）。
    [string[]]$FilterClass,
    [string]$FilterMethod,
    # 重跑上次对应套件 TRX 中失败的用例（自动读取 TestResults/Tests/{Suite}.trx）。
    [switch]$LastFailed,
    # Regenerate golden screenshot baselines instead of comparing:
    # .\test.ps1 -UpdateGolden  ->  runs the Golden tests with CAFE_GOLDEN_UPDATE=1.
    # Commit the refreshed PNGs under tests/Cafe.Launcher.HeadlessTests/Baselines
    # together with the intentional visual change.
    [switch]$UpdateGolden
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'

. "$PSScriptRoot\scripts\TestRerun.ps1"

$resultsRoot = (Join-Path (Join-Path $PSScriptRoot 'TestResults') 'Tests').Replace('\', '/')
$projects = @(
    @{
        Name = 'Unit'
        Project = 'tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj'
    },
    @{
        Name = 'Headless'
        Project = 'tests/Cafe.Launcher.HeadlessTests/Cafe.Launcher.HeadlessTests.csproj'
    }
)

# MTP 的挂起检测扩展：5 分钟无测试活动即中止测试宿主，防止死锁永久挂起；None 表示
# 不生成额外的 dump 文件。Golden 更新也依赖先安装同一个扩展包。
$hangGuard = @('--hangdump', '--hangdump-timeout', '5m', '--hangdump-type', 'None')

if ($UpdateGolden) {
    # 黄金截图只允许重头更新：任何筛选器都会把
    # "零个测试匹配筛选器"和"实际只更新了一部分"的结果混在一起，直接拒绝。
    if ($FilterClass -or $FilterMethod -or $LastFailed) {
        throw '-UpdateGolden 不能与筛选参数或 -LastFailed 同时使用；请让它固定跑 Golden 测试。'
    }

    if ($Suite -eq 'Unit') {
        throw '-UpdateGolden 不能与 -Suite Unit 同时使用；Golden 测试只在 Headless 套件。'
    }

    $env:CAFE_GOLDEN_UPDATE = '1'
    try {
        dotnet test --project $projects[1].Project -c $Configuration `
            --results-directory $resultsRoot `
            --filter-method '*Golden*' `
            --report-trx --report-trx-filename 'Golden.trx' `
            @hangGuard
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }
    finally {
        Remove-Item Env:CAFE_GOLDEN_UPDATE -ErrorAction SilentlyContinue
    }

    exit 0
}

$selected = if ($Suite -eq 'All') { $projects } else { $projects | Where-Object { $_.Name -eq $Suite } }

if ($LastFailed) {
    if ($Suite -eq 'All') {
        throw '-LastFailed 需要明确指定 -Suite Unit 或 -Suite Headless，以便只读取对应套件的 TRX。'
    }
    if ($FilterClass -or $FilterMethod) {
        throw '-LastFailed 不能与 -FilterClass 或 -FilterMethod 同时使用。'
    }

    $rerunMethods = @(Get-FailedTestMethods -TrxPath (Join-Path $resultsRoot "$Suite.trx"))
    if ($rerunMethods.Count -eq 0) {
        Write-Host "No failed tests found in TestResults/Tests/$Suite.trx; nothing to rerun."
        exit 0
    }

    $FilterMethod = $rerunMethods
    Write-Host "Rerunning $($rerunMethods.Count) failed test method(s) from $Suite.trx."
}

foreach ($projectInfo in $selected) {
    $arguments = @(
        'test', '--project', $projectInfo.Project, '-c', $Configuration,
        '--results-directory', $resultsRoot,
        '--report-trx', '--report-trx-filename', "$($projectInfo.Name).trx"
    )
    foreach ($classFilter in @($FilterClass | ForEach-Object { $_ -split ',' } | ForEach-Object { $_.Trim() } | Where-Object { $_ })) {
        $arguments += @('--filter-class', $classFilter)
    }
    foreach ($methodFilter in @($FilterMethod | Where-Object { $_ })) {
        $arguments += @('--filter-method', $methodFilter)
    }

    $arguments += $hangGuard
    dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        $exitCode = $LASTEXITCODE
        Write-Host "Rerun failed $($projectInfo.Name) tests with: pwsh ./test.ps1 -Suite $($projectInfo.Name) -LastFailed"
        exit $exitCode
    }
}

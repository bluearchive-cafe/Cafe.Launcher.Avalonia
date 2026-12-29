param(
    [switch]$NoRestore
)

. "$PSScriptRoot/scripts/ScriptCommon.ps1"
$repoRoot = Initialize-RepoScript
. "$repoRoot/scripts/CoverageBranchCounts.ps1"
$threshold = 0.50
# 覆盖率仅采集单元套件（Cafe.Launcher.Tests），不再给串行 HeadlessTests 加插桩；
# 棘轮只守核心业务程序集（Cafe.Launcher.Core + Cafe.Launcher.Updater.Core），
# 不再对表现层（Cafe.Launcher.UI）强制全局高棘轮。
# 2026-12-29 摘出 Headless 覆盖率并改为只守 Core（Core + Updater.Core）后实测：
# Core 手写行 89.65%（11,215/12,510）、分支下限 83.30%（3,912/4,696），
# 按 0.1–0.25pp 余量规则定为 0.8940／0.8305。
$lineBaseline = 0.8940
$branchBaseline = 0.8305
$resultsRoot = "$repoRoot/TestResults/Coverage"

$repositoryRoot = [IO.Path]::GetFullPath($repoRoot)
$repositoryRootPrefix = $repositoryRoot.TrimEnd([IO.Path]::DirectorySeparatorChar, [IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar

if (Test-Path -LiteralPath $resultsRoot) {
    Remove-Item -LiteralPath $resultsRoot -Recurse -Force
}

New-Item -ItemType Directory -Path $resultsRoot | Out-Null

$projects = @(
    @{
        Name = 'Unit'
        Project = "$repoRoot/tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj"
        ResultsDirectory = Join-Path $resultsRoot 'unit'
    }
)

$reportPaths = @{}

function Invoke-CoverageRun {
    param($ProjectInfo)

    $project = $ProjectInfo.Project
    $projectResults = $ProjectInfo.ResultsDirectory
    # Microsoft Code Coverage 通过运行时分析器收集，不重写磁盘程序集。
    $hangGuard = Get-TestHangGuardArguments
    dotnet test --project $project -c Debug --no-restore `
        --results-directory $projectResults `
        --report-trx --report-trx-filename "$($ProjectInfo.Name).trx" `
        @hangGuard `
        --coverage --coverage-output-format cobertura `
        --coverage-output "$($ProjectInfo.Name).cobertura.xml" | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $reportPath = Join-Path $projectResults "$($ProjectInfo.Name).cobertura.xml"
    if (-not (Test-Path -LiteralPath $reportPath)) {
        throw "Expected a Cobertura report at '$reportPath'."
    }

    return $reportPath
}

# 甄别"收集未生效"的空壳报告：真实报告有数万条 line 记录，空壳只有个位到百位，
# 阈值取 1000 与两侧均差数量级——只用于退化检测，不是覆盖率度量。
$minimumReportedLines = 1000

function Test-ReportHasData {
    param($ReportPath)

    [xml]$coverageXml = Get-Content -LiteralPath $ReportPath -Raw
    $lineCount = 0
    foreach ($package in @($coverageXml.coverage.packages.package)) {
        foreach ($class in @($package.classes.class)) {
            $lineCount += @($class.lines.line).Count
        }
    }

    return $lineCount -ge $minimumReportedLines
}

foreach ($projectInfo in $projects) {
    $project = $projectInfo.Project
    $projectResults = $projectInfo.ResultsDirectory

    if (-not $NoRestore) {
        dotnet restore $project
        if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    }

    New-Item -ItemType Directory -Path $projectResults -Force | Out-Null

    $reportPath = Invoke-CoverageRun $projectInfo
    if (-not (Test-ReportHasData $reportPath)) {
        throw "Coverage report for $($projectInfo.Name) contains too few line records: '$reportPath'."
    }

    $reportPaths[$projectInfo.Name] = $reportPath
}

$coreLineCoverage = @{}
$coreBranchCoverage = @{}
$allLineCoverage = @{}
$allBranchCoverage = @{}

# 核心程序集必须出现在报告里，防止 <sources> 路径解析退化导致程序集静默从分母消失。
$coreAssemblyRoots = @(
    'src/Cafe.Launcher.Core',
    'src/Cafe.Launcher.Updater.Core'
)
$corePrefixes = @($coreAssemblyRoots | ForEach-Object {
    [IO.Path]::GetFullPath((Join-Path $repositoryRoot $_)) + [IO.Path]::DirectorySeparatorChar
})
$countedSourceFiles = @{}
foreach ($coreRoot in $coreAssemblyRoots) {
    $countedSourceFiles[$coreRoot] = @{}
}

foreach ($reportPath in $reportPaths.Values) {
    [xml]$coverageXml = Get-Content -LiteralPath $reportPath -Raw
    $sourceRoots = @($coverageXml.coverage.sources.source |
        ForEach-Object { [string]$_ } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) } |
        ForEach-Object { [IO.Path]::GetFullPath($_) })

    foreach ($package in @($coverageXml.coverage.packages.package)) {
        foreach ($class in @($package.classes.class)) {
            $relativePath = $class.filename -replace '[\\/]', [string][IO.Path]::DirectorySeparatorChar
            # Coverlet 报告相对 <sources> 根；Microsoft Code Coverage 直接写绝对路径。
            $candidates = if ([IO.Path]::IsPathRooted($relativePath)) {
                @($relativePath)
            }
            else {
                @($sourceRoots | ForEach-Object {
                    [IO.Path]::GetFullPath((Join-Path $_ $relativePath))
                })
            }
            $fullPath = $null
            foreach ($candidate in $candidates) {
                if (
                    $candidate.StartsWith($repositoryRootPrefix, [StringComparison]::OrdinalIgnoreCase) -and
                    (Test-Path -LiteralPath $candidate -PathType Leaf)
                ) {
                    $fullPath = $candidate
                    break
                }
            }

            if ($null -eq $fullPath) {
                continue
            }

            $extension = [IO.Path]::GetExtension($fullPath)
            $pathSegments = $relativePath.Split(
                [IO.Path]::DirectorySeparatorChar,
                [IO.Path]::AltDirectorySeparatorChar)

            if (
                $extension -ne '.cs' -or
                $pathSegments -contains 'bin' -or
                $pathSegments -contains 'obj' -or
                $fullPath -match '[\\/]Resources[\\/]LauncherStrings\.Designer\.cs$' -or
                $fullPath -match '[\\/]Resources[\\/]LauncherResourceCatalog\.Generated\.cs$'
            ) {
                continue
            }

            $isCoreFile = $false
            for ($i = 0; $i -lt $coreAssemblyRoots.Count; $i++) {
                if ($fullPath.StartsWith($corePrefixes[$i], [StringComparison]::OrdinalIgnoreCase)) {
                    $countedSourceFiles[$coreAssemblyRoots[$i]][$fullPath] = $true
                    $isCoreFile = $true
                    break
                }
            }

            foreach ($line in @($class.lines.line)) {
                $lineNumber = [int]$line.number
                $lineKey = "$fullPath|$lineNumber"
                $lineHit = ([int]$line.hits) -gt 0

                if (-not $allLineCoverage.ContainsKey($lineKey)) {
                    $allLineCoverage[$lineKey] = $lineHit
                }
                elseif ($lineHit) {
                    $allLineCoverage[$lineKey] = $true
                }

                if ($isCoreFile) {
                    if (-not $coreLineCoverage.ContainsKey($lineKey)) {
                        $coreLineCoverage[$lineKey] = $lineHit
                    }
                    elseif ($lineHit) {
                        $coreLineCoverage[$lineKey] = $true
                    }
                }

                if ($line.branch -ne 'True') {
                    continue
                }

                $branchKey = "$($package.name)|$($class.name)|$lineKey"
                Add-CoverageBranchCount -Counts $allBranchCoverage -Key $branchKey `
                    -ConditionCoverage $line.GetAttribute('condition-coverage') `
                    -Location "${fullPath}:$lineNumber in '$reportPath'"

                if ($isCoreFile) {
                    Add-CoverageBranchCount -Counts $coreBranchCoverage -Key $branchKey `
                        -ConditionCoverage $line.GetAttribute('condition-coverage') `
                        -Location "${fullPath}:$lineNumber in '$reportPath'"
                }
            }
        }
    }
}

foreach ($coreRoot in $coreAssemblyRoots) {
    $countedFileCount = $countedSourceFiles[$coreRoot].Count
    if ($countedFileCount -eq 0) {
        throw ("Coverage report contains no counted source file from {0}. " -f $coreRoot) +
            'The report <sources> root probably no longer resolves this project''s class filenames; ' +
            'fix the resolution in coverage.ps1 instead of letting the assembly drop out of the ratio.'
    }
}

$coreValidLineCount = $coreLineCoverage.Count
if ($coreValidLineCount -eq 0) {
    throw 'Expected at least one handwritten C# line in Core coverage reports.'
}
$coreCoveredLineCount = @($coreLineCoverage.Values | Where-Object { $_ }).Count
$lineRatio = $coreCoveredLineCount / $coreValidLineCount

$coreValidBranchCount = 0
$coreCoveredBranchCount = 0
foreach ($counter in $coreBranchCoverage.Values) {
    $coreValidBranchCount += $counter.Total
    $coreCoveredBranchCount += $counter.Covered
}
if ($coreValidBranchCount -eq 0) {
    throw 'Expected at least one handwritten C# branch in Core coverage reports.'
}
$branchRatio = $coreCoveredBranchCount / $coreValidBranchCount

$allValidLineCount = $allLineCoverage.Count
$allCoveredLineCount = @($allLineCoverage.Values | Where-Object { $_ }).Count
$allLineRatio = if ($allValidLineCount -gt 0) { $allCoveredLineCount / $allValidLineCount } else { 0 }

$allValidBranchCount = 0
$allCoveredBranchCount = 0
foreach ($counter in $allBranchCoverage.Values) {
    $allValidBranchCount += $counter.Total
    $allCoveredBranchCount += $counter.Covered
}
$allBranchRatio = if ($allValidBranchCount -gt 0) { $allCoveredBranchCount / $allValidBranchCount } else { 0 }

Write-Output ("Core handwritten C# line coverage (Core + Updater.Core): {0:N2}% ({1}/{2})" -f ($lineRatio * 100), $coreCoveredLineCount, $coreValidLineCount)
Write-Output ("Core handwritten C# branch coverage lower bound: {0:N2}% ({1}/{2})" -f ($branchRatio * 100), $coreCoveredBranchCount, $coreValidBranchCount)
Write-Output ("Core baseline slack: lines {0:+0.00;-0.00;0.00}pp, branches {1:+0.00;-0.00;0.00}pp" -f (($lineRatio - $lineBaseline) * 100), (($branchRatio - $branchBaseline) * 100))
Write-Output ("Overall unit-suite C# coverage (informational): lines {0:N2}% ({1}/{2}), branches {3:N2}% ({4}/{5})" -f ($allLineRatio * 100), $allCoveredLineCount, $allValidLineCount, ($allBranchRatio * 100), $allCoveredBranchCount, $allValidBranchCount)
Write-Output ("Unit report: {0}" -f $reportPaths.Unit)

if ($lineRatio -lt $threshold -or $branchRatio -lt $threshold) {
    Write-Error ("Core coverage threshold not met. Required {0:P0}; lines {1:N2}%, branches {2:N2}%." -f $threshold, ($lineRatio * 100), ($branchRatio * 100))
    exit 1
}

# Ratchet baselines are measured on Windows (the platform CI enforces); platform-gated branches
# (e.g. Linux procfs) are structurally unreachable elsewhere, so non-Windows hosts only enforce the floor.
if ($IsWindows) {
    if ($lineRatio -lt $lineBaseline -or $branchRatio -lt $branchBaseline) {
        Write-Error ("Core coverage baseline regressed. Required lines {0:N2}%, branches {1:N2}%; actual lines {2:N2}%, branches {3:N2}%." -f ($lineBaseline * 100), ($branchBaseline * 100), ($lineRatio * 100), ($branchRatio * 100))
        exit 1
    }
}
else {
    Write-Output "Core coverage ratchet baseline check skipped (enforced on Windows only)."
}

exit 0

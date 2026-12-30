# 从 test.ps1 生成的 TRX 报告中提取失败的测试方法名，供 -LastFailed 仅重跑失败用例。
# 共用同一方法的 Theory 用例会合并为一个完整方法名（不带通配符时，MTP 会匹配该方法及其全部用例）。
function Get-FailedTestMethods {
    param([Parameter(Mandatory)][string]$TrxPath)

    if (-not (Test-Path -LiteralPath $TrxPath -PathType Leaf)) {
        return @()
    }

    # MTP 在测试执行期间流式写入 TRX；若测试宿主崩溃或因挂起被中止，可能留下截断的 XML。
    try {
        [xml]$trx = Get-Content -LiteralPath $TrxPath -Raw
    }
    catch {
        Write-Warning "TRX report is incomplete or unreadable ($TrxPath): $($_.Exception.Message)"
        return @()
    }

    if ($null -eq $trx.TestRun -or $null -eq $trx.TestRun.Results) {
        return @()
    }

    $methodByTestId = @{}
    foreach ($unitTest in @($trx.TestRun.TestDefinitions.UnitTest)) {
        if ($null -ne $unitTest.TestMethod) {
            $methodByTestId[[string]$unitTest.id] = [string]$unitTest.TestMethod.name
            $className = [string]$unitTest.TestMethod.className
            if ($className -and $unitTest.TestMethod.name) {
                $methodByTestId[[string]$unitTest.id] = "$className.$($unitTest.TestMethod.name)"
            }
        }
    }

    $failureOutcomes = @('Failed', 'Error', 'Timeout')
    $failed = foreach ($result in @($trx.TestRun.Results.UnitTestResult)) {
        if ($failureOutcomes -contains [string]$result.outcome) {
            $id = [string]$result.testId
            if ($methodByTestId.ContainsKey($id) -and $methodByTestId[$id]) {
                $methodByTestId[$id]
            }
        }
    }

    return @($failed | Sort-Object -Unique)
}

# 为每个方法名分别输出一个原生 --filter-method 参数。将多个方法拼接为单个空格分隔值
# 在 xUnit/MTP 中会匹配到 0 个测试（退出码 8）。
function Get-MethodFilterArguments {
    param([string[]]$Method)

    $arguments = @()
    foreach ($name in @($Method | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })) {
        $arguments += @('--filter-method', $name)
    }

    return ,$arguments
}

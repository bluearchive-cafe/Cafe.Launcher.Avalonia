# Reads failed test method names from a TRX report produced by test.ps1 so -LastFailed
# can rerun only those tests. Theory cases sharing a method collapse to one full method
# name (without a wildcard, MTP matches the method and all its cases).
function Get-FailedTestMethods {
    param([Parameter(Mandatory)][string]$TrxPath)

    if (-not (Test-Path -LiteralPath $TrxPath -PathType Leaf)) {
        return @()
    }

    # MTP streams TRX while tests run; a crashed or hang-aborted host can leave truncated XML.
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

# Emits one native --filter-method per method name. Joining multiple methods into a
# single space-separated value matches zero tests in xUnit/MTP (exit code 8).
function Get-MethodFilterArguments {
    param([string[]]$Method)

    $arguments = @()
    foreach ($name in @($Method | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })) {
        $arguments += @('--filter-method', $name)
    }

    return ,$arguments
}

$ErrorActionPreference = 'Stop'

function Initialize-RepoScript {
    Set-Variable -Name ErrorActionPreference -Value 'Stop' -Scope 1
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:AVALONIA_TELEMETRY_OPTOUT = '1'
    $env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'

    # Emit and decode console output as UTF-8 so Chinese text (commit messages,
    # resx values, tool output) survives the system's active code page.
    try { [Console]::OutputEncoding = [System.Text.Encoding]::UTF8 } catch { }

    return ([IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))).Replace('\', '/').TrimEnd('/')
}

function Invoke-Checked {
    param(
        [Parameter(Mandatory)]
        [string]$FilePath,
        [Parameter(Mandatory)]
        [AllowEmptyCollection()]
        [string[]]$Arguments,
        [Parameter(Mandatory)]
        [string]$FailureMessage
    )

    & $FilePath @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw $FailureMessage
    }
}

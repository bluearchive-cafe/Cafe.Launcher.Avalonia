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

function Write-Utf8NoBomFile {
    param(
        [Parameter(Mandatory)]
        [string]$Path,
        [Parameter(Mandatory)]
        [AllowEmptyString()]
        [string]$Content
    )

    [System.IO.File]::WriteAllText($Path, $Content, [System.Text.UTF8Encoding]::new($false))
}

function Resolve-SevenZipCommand {
    $command = Get-Command 7z, 7zz -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $command) {
        throw '7z / 7zz was not found on PATH.'
    }

    return $command
}

function Assert-NonEmptyDirectory {
    param(
        [Parameter(Mandatory)]
        [string]$Path,
        [Parameter(Mandatory)]
        [string]$MissingMessage,
        [Parameter(Mandatory)]
        [string]$EmptyMessage
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Container)) {
        throw $MissingMessage
    }

    if ((Get-ChildItem -LiteralPath $Path -Force | Measure-Object).Count -eq 0) {
        throw $EmptyMessage
    }
}

function Split-ArgumentList {
    param(
        [AllowEmptyCollection()]
        [string[]]$Values = @()
    )

    return @(
        $Values |
            ForEach-Object { $_ -split ',' } |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ }
    )
}

function Get-TestHangGuardArguments {
    param(
        [string]$Timeout = '5m'
    )

    return @('--hangdump', '--hangdump-timeout', $Timeout, '--hangdump-type', 'None')
}

param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('ui', 'i18n', 'updater')]
    [string]$Task
)

$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'

if ($Task -eq 'i18n') {
    & "$PSScriptRoot\scripts\Generate-LocalizationCatalog.ps1"
    if (-not $?) { exit $LASTEXITCODE }

    & "$PSScriptRoot\scripts\Test-LocalizationContract.ps1"
    if (-not $?) { exit $LASTEXITCODE }
    exit 0
}

if ($Task -eq 'updater') {
    dotnet build ./src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj -c Debug
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & "$PSScriptRoot\test.ps1" -Suite Unit -FilterClass '*Updater*,*Update*,*SelfUpdate*'
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    exit 0
}

& "$PSScriptRoot\test.ps1" -Suite Unit -FilterClass '*UiStyleContractTests'
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& "$PSScriptRoot\test.ps1" -Suite Headless
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

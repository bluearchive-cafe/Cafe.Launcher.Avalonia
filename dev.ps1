param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('ui', 'i18n', 'updater')]
    [string]$Task
)

. "$PSScriptRoot/scripts/ScriptCommon.ps1"
$repoRoot = Initialize-RepoScript

if ($Task -eq 'i18n') {
    & "$repoRoot/scripts/Generate-LocalizationCatalog.ps1"
    if (-not $?) { exit ($LASTEXITCODE ? $LASTEXITCODE : 1) }

    & "$repoRoot/scripts/Test-LocalizationContract.ps1"
    if (-not $?) { exit ($LASTEXITCODE ? $LASTEXITCODE : 1) }
    exit 0
}

if ($Task -eq 'updater') {
    dotnet build "$repoRoot/src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj" -c Debug
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    & "$repoRoot/test.ps1" -Suite Unit -FilterClass '*Updater*,*Update*,*SelfUpdate*'
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    exit 0
}

& "$repoRoot/test.ps1" -Suite Unit -FilterClass '*UiStyleContractTests'
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& "$repoRoot/test.ps1" -Suite Headless
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

param(
    [switch]$IncludeUpdater,
    [switch]$NoRestore
)

. "$PSScriptRoot/scripts/ScriptCommon.ps1"
$repoRoot = Initialize-RepoScript

if (-not $NoRestore) {
    dotnet restore "$repoRoot/src/Cafe.Launcher/Cafe.Launcher.csproj"
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

dotnet build "$repoRoot/src/Cafe.Launcher/Cafe.Launcher.csproj" -c Debug --no-restore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($IncludeUpdater) {
    $updaterArgs = @('build', "$repoRoot/src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj", '-c', 'Debug')
    if ($NoRestore) { $updaterArgs += '--no-restore' }
    dotnet @updaterArgs
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}

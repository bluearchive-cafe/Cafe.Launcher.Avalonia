. "$PSScriptRoot/scripts/ScriptCommon.ps1"
$repoRoot = Initialize-RepoScript

# 纯文本扫描、无 dotnet 依赖，放在最前 fail-fast。
# 成功路径为自然落空、不设 $LASTEXITCODE：全新会话中它仍是 $null，
# $null -ne 0 恒为真会把整个 verify 短路成静默成功，故用 $? 判定。
& "$repoRoot/scripts/Test-LocalizationContract.ps1"
if (-not $?) { exit ($LASTEXITCODE ? $LASTEXITCODE : 1) }

dotnet restore "$repoRoot/Cafe.Launcher.slnx"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& "$repoRoot/build.ps1" -NoRestore -IncludeUpdater
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& "$repoRoot/coverage.ps1" -NoRestore
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$osArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
$releaseRid = if ($IsWindows) {
    if ($osArch -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'win-arm64' } else { 'win-x64' }
}
elseif ($IsMacOS) {
    if ($osArch -eq [System.Runtime.InteropServices.Architecture]::X64) { 'osx-x64' } else { 'osx-arm64' }
}
else {
    if ($osArch -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'linux-arm64' } else { 'linux-x64' }
}

# RID restore rewrites packages.lock.json with runtime-specific sections, which breaks locked mode.
# Restore the exact pre-verify bytes in finally (even on failure or exit) so uncommitted lock edits survive.
. "$repoRoot/scripts/PackageLockSnapshot.ps1"
$lockSnapshot = Save-PackageLockSnapshot -RootDirectories @("$repoRoot/src", "$repoRoot/tests")
try {
    dotnet restore "$repoRoot/src/Cafe.Launcher/Cafe.Launcher.csproj" -r $releaseRid
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    dotnet restore "$repoRoot/tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj" -r $releaseRid
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    dotnet build "$repoRoot/src/Cafe.Launcher/Cafe.Launcher.csproj" -c Release -r $releaseRid --no-restore
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $hangGuard = Get-TestHangGuardArguments
    dotnet test --project "$repoRoot/tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj" -c Release -r $releaseRid --no-restore --filter-class '*ResxResourceContractTests' @hangGuard
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    # Release enables trimming and NativeAOT for the updater on win-x64. Publish
    # the helper separately so local verification catches the same linker/AOT
    # failures that the installer job would catch in CI.
    $updaterProject = "$repoRoot/src/Cafe.Launcher.Updater/Cafe.Launcher.Updater.csproj"
    $updaterPublish = "$repoRoot/artifacts/verify-updater/$releaseRid"
    Remove-Item -LiteralPath $updaterPublish -Recurse -Force -ErrorAction SilentlyContinue
    dotnet publish $updaterProject -c Release -r $releaseRid -p:RestoreLockedMode=false -o $updaterPublish
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    $updaterExecutable = if ($IsWindows) {
        Join-Path $updaterPublish 'Cafe.Launcher.Updater.exe'
    } else {
        Join-Path $updaterPublish 'Cafe.Launcher.Updater'
    }
    if (-not (Test-Path -LiteralPath $updaterExecutable -PathType Leaf)) {
        throw "Release updater publish output is missing '$updaterExecutable'."
    }
    & $updaterExecutable --help | Out-Host
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
    Restore-PackageLockSnapshot -Snapshot $lockSnapshot
}

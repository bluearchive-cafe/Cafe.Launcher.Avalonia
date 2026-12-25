$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'

# 纯文本扫描、无 dotnet 依赖，放在最前 fail-fast。
# 成功路径为自然落空、不设 $LASTEXITCODE：全新会话中它仍是 $null，
# $null -ne 0 恒为真会把整个 verify 短路成静默成功，故用 $? 判定。
& "$PSScriptRoot\scripts\Test-LocalizationContract.ps1"
if (-not $?) { exit $LASTEXITCODE }

& "$PSScriptRoot\build.ps1"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

& "$PSScriptRoot\coverage.ps1"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$releaseRid = if ($IsWindows) {
    'win-x64'
}
elseif ($IsMacOS) {
    'osx-arm64'
}
else {
    'linux-x64'
}

# RID restore rewrites packages.lock.json with runtime-specific sections, which breaks locked mode.
# Restore the exact pre-verify bytes in finally (even on failure or exit) so uncommitted lock edits survive.
. "$PSScriptRoot/scripts/PackageLockSnapshot.ps1"
$lockSnapshot = Save-PackageLockSnapshot -RootDirectories @("$PSScriptRoot/src", "$PSScriptRoot/tests")
try {
    dotnet restore ./src/Cafe.Launcher/Cafe.Launcher.csproj -r $releaseRid
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
    dotnet build ./src/Cafe.Launcher/Cafe.Launcher.csproj -c Release --no-restore
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

    dotnet test --project ./tests/Cafe.Launcher.Tests/Cafe.Launcher.Tests.csproj -c Release --no-restore --filter-class '*ResxResourceContractTests' --hangdump --hangdump-timeout 5m --hangdump-type None
    if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
}
finally {
    Restore-PackageLockSnapshot -Snapshot $lockSnapshot
}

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

& "$repoRoot/test.ps1" -Suite Headless
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$osArch = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
$releaseRid = if ($IsWindows) {
    if ($osArch -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'win-arm64' } else { 'win-x64' }
}
else {
    if ($osArch -eq [System.Runtime.InteropServices.Architecture]::Arm64) { 'linux-arm64' } else { 'linux-x64' }
}

# 指定 RID 的 restore 会向 packages.lock.json 写入运行时特定段落，进而破坏锁定模式。
# 在 finally 中按字节精确恢复验证前的快照（即使失败或提前退出），确保未提交的锁文件改动不受影响。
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

    # Release 配置会在 win-x64 上为更新程序启用裁剪与 NativeAOT。
    # 单独发布该辅助程序，以便本地验证能提前捕获与 CI 安装包任务相同的链接器/AOT 错误。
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

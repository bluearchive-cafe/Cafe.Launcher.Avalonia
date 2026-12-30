<#
.SYNOPSIS
    准备新版本发布：递增版本号、校验更新日志、更新版本文件、创建 tag 并推送。
    实际构建以及在源码仓库和分发仓库创建 GitHub Release 由 CI（release.yml）完成。

.DESCRIPTION
    本脚本自动完成发布流程中的本地步骤：
    1. 从 src/Cafe.Launcher/Cafe.Launcher.csproj（<VersionPrefix>）读取当前版本
    2. 按指定的递增方式计算新版本号
    3. 校验 CHANGELOG_RELEASE.md 中的版本标题与内容
    4. 将新版本写回 .csproj，并同步更新 installer/linux/arch/PKGBUILD 与 .SRCINFO
    5. 提交版本更新
    6. 创建附注 tag
    7. 将提交与 tag 原子推送到 origin

    tag 推送后，.github/workflows/release.yml 会自动触发构建，并在源码仓库和
    bluearchive-cafe/Cafe.Launcher.Avalonia_Release 创建对应的 GitHub Release 及产物。

.PARAMETER VersionBump
    版本递增方式：
      "patch"   → 1.0.0 → 1.0.1（默认）
      "minor"   → 1.0.0 → 1.1.0
      "major"   → 1.0.0 → 2.0.0
      "1.2.3"   → 显式指定版本号
      代号版本使用非测试连字符标签（例如 "2.0.0-nexon"）；alpha/beta/rc 标签
      （例如 "2.0.0-beta.1"）会被识别为测试预发布版本。

.PARAMETER DryRun
    仅预览变更，不修改任何文件，也不创建提交或 tag。

.PARAMETER SkipPush
    仅在本地提交并打 tag，不推送到 origin。

.PARAMETER Force
    允许工作区存在未提交改动以及覆盖已有 tag；绝不强推分支。
    仅当远端 tag 仍指向预检时的对象时才允许覆盖。

.EXAMPLE
    .\release.ps1 patch
    从 1.0.0 递增到 1.0.1，校验更新日志，提交、打 tag 并推送。

.EXAMPLE
    .\release.ps1 minor -DryRun
    预览递增到下一个 minor 版本时的变更。

.EXAMPLE
    .\release.ps1 2.0.0-beta.1
    显式指定预发布版本号。

.EXAMPLE
    .\release.ps1 2.0.0-nexon
    显式指定处于稳定更新通道的代号版本号。

.EXAMPLE
    .\release.ps1 patch -SkipPush
    仅在本地递增版本、提交并打 tag，不推送到远端。
#>

[CmdletBinding()]
param(
    [Parameter(Position = 0)]
    [string]$VersionBump = "patch",

    [switch]$DryRun,

    [switch]$SkipPush,

    [switch]$Force
)

. "$PSScriptRoot/scripts/ScriptCommon.ps1"
$repoRoot = Initialize-RepoScript

# ── 路径定义 ────────────────────────────────────────────────────────────────
$ScriptDir   = Split-Path -Parent $MyInvocation.MyCommand.Path
$CsprojRelativePath = "src/Cafe.Launcher/Cafe.Launcher.csproj"
$CsprojPath  = Join-Path $ScriptDir $CsprojRelativePath
$CsprojName  = "Cafe.Launcher.csproj"
$ArchPkgbuildRelativePath = "installer/linux/arch/PKGBUILD"
$ArchPkgbuildPath = Join-Path $ScriptDir $ArchPkgbuildRelativePath
$ArchSrcinfoRelativePath = "installer/linux/arch/.SRCINFO"
$ArchSrcinfoPath = Join-Path $ScriptDir $ArchSrcinfoRelativePath
$ChangelogFile = Join-Path $ScriptDir "CHANGELOG_RELEASE.md"

# ── 辅助函数 ────────────────────────────────────────────────────────────────
function Write-Step([string]$message) {
    Write-Host ":: " -NoNewline -ForegroundColor Cyan
    Write-Host $message -ForegroundColor White
}

function Write-OK([string]$message) {
    Write-Host "   [$message]" -ForegroundColor Green
}

function Write-Warn([string]$message) {
    Write-Host "   [!] $message" -ForegroundColor Yellow
}

function Write-Fail([string]$message) {
    Write-Host "   [X] $message" -ForegroundColor Red
}

function Invoke-External(
    [string]$filePath,
    [string[]]$arguments,
    [string]$description
) {
    if ($DryRun) {
        Write-Host "   [dry-run] $description" -ForegroundColor DarkGray
        return
    }
    Write-Host "   $description" -ForegroundColor DarkGray
    $global:LASTEXITCODE = 0
    & $filePath @arguments *>&1 | ForEach-Object { Write-Host "   $_" }
    if ($LASTEXITCODE -ne 0) {
        throw "$description failed (exit code: $LASTEXITCODE)"
    }
}

. (Join-Path $ScriptDir "scripts/ReleaseVersion.ps1")

# ── 前置检查 ────────────────────────────────────────────────────────────────
Write-Step "Checking prerequisites"

if (-not (Get-Command git -ErrorAction SilentlyContinue)) {
    Write-Fail "git is not available. Install from https://git-scm.com/"
    exit 1
}
Write-OK "git found"

if (-not (Test-Path $CsprojPath)) {
    Write-Fail "$CsprojName not found at $CsprojPath"
    exit 1
}
Write-OK "$CsprojName found"

# 检查工作区状态：仅拦截已跟踪文件的未提交改动，忽略未跟踪（??）或被忽略（!!）的文件
if (-not $Force) {
    $dirty = git -C $ScriptDir status --porcelain 2>&1 | Where-Object { $_ -match '^\s*[MADRC]' }
    if ($dirty) {
        Write-Fail "Working tree has uncommitted changes to tracked files:"
        Write-Host ($dirty -join "`n")
        Write-Host ""
        Write-Host "  Use -Force to skip this check, or commit/stash your changes first."
        exit 1
    }
}
Write-OK "Working tree clean (no pending changes to tracked files)"

# ── 读取当前版本 ────────────────────────────────────────────────────────────
Write-Step "Reading current version"

try {
    $currentVersion = (& (Join-Path $ScriptDir "scripts/Read-LauncherVersion.ps1")).VersionPrefix
}
catch {
    Write-Fail $_.Exception.Message
    exit 1
}
Write-OK "Current version: $currentVersion"

# ── 计算新版本 ──────────────────────────────────────────────────────────────
Write-Step "Computing new version"

try {
    $newVersion = Resolve-ReleaseVersion -CurrentVersion $currentVersion -VersionBump $VersionBump
}
catch {
    Write-Fail $_.Exception.Message
    exit 1
}
if ($VersionBump -eq $newVersion) {
    Write-OK "Explicit version: $newVersion"
}
else {
    Write-OK "Bump $VersionBump : $currentVersion → $newVersion"
}

# ── 检查已有 tag ────────────────────────────────────────────────────────────
$tagName = "v$newVersion"

if (-not $Force) {
    $existingTag = git -C $ScriptDir rev-parse --verify "refs/tags/$tagName" 2>$null
    if ($LASTEXITCODE -eq 0) {
        Write-Fail "Tag $tagName already exists (points to $existingTag)"
        Write-Host "  Use -Force to overwrite, or choose a different version."
        exit 1
    }
}

if (-not $SkipPush -and -not $DryRun) {
    . (Join-Path $ScriptDir "scripts/ReleasePush.ps1")
    $pushArguments = Get-ReleasePushArguments -Repository $ScriptDir -TagName $tagName -Force:$Force
}

Write-Step "Checking release notes"
$isPrerelease = Test-ReleasePrereleaseVersion -Version $tagName

$changelog = Assert-ReleaseChangelog -ChangelogPath $ChangelogFile -NewVersion $newVersion

if ($DryRun) {
    Write-Host $changelog
    Write-Host ""
    Write-Step "Dry run summary"
    Write-Host "  Version:       $currentVersion → $newVersion"
    Write-Host "  Tag:           $tagName"
    Write-Host "  Prerelease:    $isPrerelease"
    Write-Host "  Changelog:     preview above"
    Write-Host "  Would modify:  $CsprojName, PKGBUILD, .SRCINFO"
    Write-Host "  Would commit:  chore: bump version to $tagName"
    exit 0
}

# ── 将新版本写入 .csproj 与 Arch 包定义 ─────────────────────────────────────
Write-Step "Writing new version to $CsprojName"

$csprojContent = Get-Content $CsprojPath -Raw
$csprojContent = $csprojContent -replace '<VersionPrefix>[^<]+</VersionPrefix>', "<VersionPrefix>$newVersion</VersionPrefix>"

# 同步更新 AssemblyVersion 与 FileVersion（纯数字 major.minor.patch.0）
$numericCore = ($newVersion -split '[-+]')[0]
$assemblyVersion = "$numericCore.0"
if ($csprojContent -match '<AssemblyVersion>[^<]+</AssemblyVersion>') {
    $csprojContent = $csprojContent -replace '<AssemblyVersion>[^<]+</AssemblyVersion>', "<AssemblyVersion>$assemblyVersion</AssemblyVersion>"
}
if ($csprojContent -match '<FileVersion>[^<]+</FileVersion>') {
    $csprojContent = $csprojContent -replace '<FileVersion>[^<]+</FileVersion>', "<FileVersion>$assemblyVersion</FileVersion>"
}

Set-Content $CsprojPath -Value $csprojContent -NoNewline
Write-OK "VersionPrefix updated: $currentVersion → $newVersion"

Set-ArchPackageVersion -Version $newVersion -PkgbuildPath $ArchPkgbuildPath -SrcinfoPath $ArchSrcinfoPath
Write-OK "Arch package pin updated: $newVersion"

# ── 提交 ────────────────────────────────────────────────────────────────────
Write-Step "Committing version bump"

$commitMsg = "chore: bump version to $tagName"
$releaseVersionFiles = @($CsprojRelativePath, $ArchPkgbuildRelativePath, $ArchSrcinfoRelativePath)
$commitResult = Commit-ReleaseVersionFiles -Repository $ScriptDir -CommitMessage $commitMsg -RelativePaths $releaseVersionFiles
if ($commitResult -eq 'committed') {
    Write-OK "Committed: $commitMsg"
}
else {
    $currentCommit = git -C $ScriptDir rev-parse --short HEAD
    Write-OK "Version already committed; using HEAD $currentCommit"
}

# ── 打 tag ──────────────────────────────────────────────────────────────────
Write-Step "Creating tag $tagName"

$tagMsg = "$tagName"
if ($isPrerelease) {
    $tagMsg = "$tagName (prerelease)"
}
$tagArgs = @("-C", $ScriptDir, "tag")
if ($Force) {
    $tagArgs += "-f"
}
$tagArgs += @("-a", $tagName, "-m", $tagMsg)
Invoke-External "git" $tagArgs "git tag $tagName"
Write-OK "Tagged: $tagName"

# ── 推送 ────────────────────────────────────────────────────────────────────
if ($SkipPush) {
    Write-Warn "Skipping push (-SkipPush). Commit and tag are local only."
    Write-Host "  To push manually: git push --atomic origin HEAD refs/tags/$tagName"
} else {
    Write-Step "Pushing to origin"
    Invoke-External "git" $pushArguments "git push --atomic origin HEAD refs/tags/$tagName"
    Write-OK "Pushed commit and tag to origin"
}

# ── 汇总输出 ────────────────────────────────────────────────────────────────
Write-Host ""
Write-Host "═══════════════════════════════════════════" -ForegroundColor Green
Write-Host "  Release prepared: $tagName"            -ForegroundColor Green
Write-Host "═══════════════════════════════════════════" -ForegroundColor Green
Write-Host "  Version:    $currentVersion → $newVersion"
Write-Host "  Tag:        $tagName"
Write-Host "  Prerelease: $isPrerelease"
Write-Host "  Changelog:  $ChangelogFile"
if ($SkipPush) {
    Write-Host "  Push:       SKIPPED (commit + tag are local)"
} else {
    Write-Host "  Push:       done"
}
Write-Host ""
Write-Host "  Next: CI (release.yml) will build and create both GitHub Releases."
$remoteUrl = git -C $ScriptDir remote get-url origin 2>$null
if ($remoteUrl -match 'github\.com[:/](.+?)(?:\.git)?$') {
    $repoSlug = $Matches[1] -replace '\.git$', ''
    Write-Host "  Watch:   https://github.com/$repoSlug/actions"
}
Write-Host "═══════════════════════════════════════════" -ForegroundColor Green
exit 0

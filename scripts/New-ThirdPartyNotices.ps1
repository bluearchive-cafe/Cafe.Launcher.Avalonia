[CmdletBinding()]
param(
    [string[]]$ProjectPaths,
    [string]$OutputPath
)

# 根据所有生产项目解析出的 NuGet 依赖图重新生成 THIRD-PARTY-NOTICES.md。
# 许可证元数据直接读取自全局包缓存中各包的 nuspec，确保输出与实际还原结果一致。
# 新增、移除或升级依赖后请运行本脚本并提交结果。
#
# 扫描全部生产项目（而非仅扫描宿主项目）可保证披露完整：仅被 Windows 自更新助手
# 引用的包不会出现在宿主项目的依赖图中，而宿主项目也只传递覆盖其直接或间接引用的项目。

. "$PSScriptRoot/ScriptCommon.ps1"
$RootDir = Initialize-RepoScript

if (-not $ProjectPaths -or $ProjectPaths.Count -eq 0) {
    $ProjectPaths = Get-ChildItem -Path (Join-Path $RootDir "src") -Recurse -Filter *.csproj |
        Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' } |
        Sort-Object FullName |
        Select-Object -ExpandProperty FullName
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $RootDir "THIRD-PARTY-NOTICES.md"
}

# "Required by" 列使用的短标签："Cafe.Launcher.UI" -> "UI"（宿主项目保持 "Cafe.Launcher"）。
function Get-ProjectLabel([string]$path) {
    $name = [System.IO.Path]::GetFileNameWithoutExtension($path)
    if ($name.StartsWith("Cafe.Launcher.", [System.StringComparison]::Ordinal)) {
        return $name.Substring("Cafe.Launcher.".Length)
    }
    return $name
}

$globalPackagesFolder = & dotnet nuget locals global-packages --list
if ($LASTEXITCODE -ne 0) {
    throw "dotnet nuget locals failed with exit code $LASTEXITCODE."
}
if ($globalPackagesFolder -match 'global-packages:\s*(.+)$') {
    $globalPackagesFolder = $Matches[1].Trim()
}
else {
    throw "Could not determine the NuGet global packages folder."
}

# 分发归档是自包含的，因此披露文件必须列出随附分发的运行时（它不会出现在
# project.assets.json 中）。切勿直接读取本机全局安装的最新运行时，以免与
# 固定 SDK 不一致导致生成结果依赖宿主机环境。
$globalJsonPath = Join-Path $RootDir "global.json"
$pinnedSdkVersion = if (Test-Path -LiteralPath $globalJsonPath) {
    (Get-Content -Raw -LiteralPath $globalJsonPath | ConvertFrom-Json).sdk.version
}
else {
    $null
}
$runtimeDescription = if ($pinnedSdkVersion) {
    "``Microsoft.NETCore.App`` from pinned .NET SDK ``$pinnedSdkVersion``"
}
else {
    "``Microsoft.NETCore.App`` from the publishing SDK"
}

$scannedProjects = @()
$libraries = [ordered]@{}
foreach ($projectPath in $ProjectPaths) {
    $resolvedProject = (Resolve-Path -LiteralPath $projectPath).Path
    $label = Get-ProjectLabel $resolvedProject
    # 顶部已扫描项目列表使用完整项目名（.csproj 名），表格中的 "Required by" 列使用短标签。
    # 宿主项目的短标签即为其自身名称，因此此处不再重复加前缀。
    $scannedProjects += [System.IO.Path]::GetFileNameWithoutExtension($resolvedProject)

    $assetsPath = Join-Path (Split-Path -Parent $resolvedProject) "obj/project.assets.json"
    if (-not (Test-Path -LiteralPath $assetsPath)) {
        throw "project.assets.json not found at '$assetsPath'. Run 'dotnet restore' on the project first."
    }

    $assets = Get-Content -Raw -LiteralPath $assetsPath | ConvertFrom-Json
    foreach ($property in $assets.libraries.PSObject.Properties) {
        # 键格式为 "PackageName/Version"
        $name, $version = $property.Name -split '/', 2
        if ($property.Value.type -ne 'package') {
            continue
        }

        if ($libraries.Contains($name)) {
            $existing = $libraries[$name]
            if ($existing.Version -ne $version) {
                # 两个项目解析出同一包的不同版本时，无法在清单中写出单一版本，直接报错而非猜测。
                throw "Package '$name' resolves to '$($existing.Version)' in one project and '$version' in '$label'."
            }
            if (-not $existing.RequiredBy.Contains($label)) {
                $existing.RequiredBy += $label
            }
        }
        else {
            $libraries[$name] = [pscustomobject]@{
                Name = $name
                Version = $version
                RequiredBy = @($label)
            }
        }
    }
}

$entries = @()
foreach ($name in ($libraries.Keys | Sort-Object -CaseSensitive:$false)) {
    $package = $libraries[$name]
    $nuspecPath = Join-Path $globalPackagesFolder ($name.ToLowerInvariant() + "/" + $package.Version.ToLowerInvariant() + "/" + $name.ToLowerInvariant() + ".nuspec")
    if (-not (Test-Path -LiteralPath $nuspecPath)) {
        Write-Warning "nuspec not found for $($package.Name) $($package.Version): $nuspecPath"
        continue
    }

    [xml]$nuspec = Get-Content -Raw -LiteralPath $nuspecPath
    $metadata = $nuspec.package.metadata

    $licenseText = $null
    if ($metadata.license) {
        $licenseText = ($metadata.license.'#text' ?? $metadata.license.InnerText ?? [string]$metadata.license).Trim()
    }

    $licenseUrl = $metadata.licenseUrl
    $projectUrl = $metadata.projectUrl
    $copyright = $metadata.copyright

    $entries += [pscustomobject]@{
        Name = $package.Name
        Version = $package.Version
        RequiredBy = ($package.RequiredBy -join ", ")
        License = $licenseText
        LicenseUrl = [string]$licenseUrl
        ProjectUrl = [string]$projectUrl
        Copyright = [string]$copyright
    }
}

# 显式使用 List 构建各行：数组字面量中若包含 -join 表达式会引发解析歧义
# （导致 -join 作用于整个数组并压扁标题）。
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("# Third-Party Notices")
$lines.Add("")
$lines.Add("This file lists the NuGet packages distributed with Cafe Launcher and their licenses.")
$lines.Add("Regenerate with ``scripts/New-ThirdPartyNotices.ps1`` after changing dependencies.")
$lines.Add("")
$lines.Add("Cafe Launcher is distributed under the MIT License; see ``LICENSE``.")
$lines.Add("")
$lines.Add("## Production projects scanned")
$lines.Add("")
$lines.Add("The table below is the union of the resolved dependency graphs of every production")
$lines.Add("project, so a package referenced by only one of them is still disclosed:")
$lines.Add("")
foreach ($projectName in ($scannedProjects | Sort-Object -CaseSensitive:$false)) {
    $lines.Add("- ``$projectName``")
}
$lines.Add("")
$lines.Add("## Self-contained .NET runtime")
$lines.Add("")
$lines.Add("Release archives are self-contained: besides the packages below they redistribute the .NET")
$lines.Add("runtime and apphost bundled with the publishing SDK — $runtimeDescription.")
$lines.Add("Both are MIT-licensed (https://github.com/dotnet/runtime/blob/main/LICENSE.TXT) and are not")
$lines.Add("resolved as NuGet packages, so they cannot appear in the table below: the table lists exactly")
$lines.Add("what ``dotnet restore`` resolves, and the RID-specific publish closure is outside its scope.")
$lines.Add("The archives carry this file and ``LICENSE`` next to the binaries.")
$lines.Add("")
$lines.Add("| Package | Version | License | Required by | Source |")
$lines.Add("| --- | --- | --- | --- | --- |")
foreach ($entry in $entries) {
    $license = $entry.License
    if ([string]::IsNullOrWhiteSpace($license)) {
        $license = if ([string]::IsNullOrWhiteSpace($entry.LicenseUrl)) { "see package" } else { "[see license]($($entry.LicenseUrl))" }
    }
    elseif ($entry.LicenseUrl) {
        $license = "$license ([text]($($entry.LicenseUrl)))"
    }

    $source = if ($entry.ProjectUrl) { $entry.ProjectUrl } else { "-" }
    $lines.Add("| $($entry.Name) | $($entry.Version) | $license | $($entry.RequiredBy) | $source |")
}

$libmpvManifestPath = Join-Path $RootDir "native/libmpv/manifest.json"
$libmpvRelease = (Get-Content -Raw -LiteralPath $libmpvManifestPath | ConvertFrom-Json).release
$lines.Add("")
$lines.Add("## Windows video background runtime")
$lines.Add("")
$lines.Add("Windows x64 builds also redistribute the pinned LGPL libmpv binary from")
$lines.Add("[zhongfly/mpv-winbuild](https://github.com/zhongfly/mpv-winbuild/releases/tag/$libmpvRelease).")
$lines.Add("This asset is restored separately from NuGet. Its manifest, source links, notices and")
$lines.Add("LGPL/GPL license texts travel in the ``libmpv`` directory; see ``libmpv/NOTICE.md``.")

Write-Utf8NoBomFile -Path $OutputPath -Content (($lines -join "`n") + "`n")
Write-Host "Wrote $($entries.Count) package entries from $($scannedProjects.Count) production projects to $OutputPath"

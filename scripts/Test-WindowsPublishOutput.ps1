[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string]$PublishDir
)

. "$PSScriptRoot/ScriptCommon.ps1"
$repository = Initialize-RepoScript
$manifestPath = Join-Path $repository 'native/libmpv/manifest.json'
$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json

foreach ($file in @(
        'Cafe.Launcher.exe',
        'Cafe.Launcher.Updater.exe',
        'LICENSE',
        'THIRD-PARTY-NOTICES.md',
        'libmpv/win-x64/libmpv-2.dll')) {
    if (-not (Test-Path -LiteralPath (Join-Path $PublishDir $file) -PathType Leaf)) {
        throw "Windows publish output is missing required file: $file"
    }
}

foreach ($file in @('LICENSE', 'THIRD-PARTY-NOTICES.md')) {
    $source = Join-Path $repository $file
    $destination = Join-Path $PublishDir $file
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash) {
        throw "Windows publish output contains an unexpected disclosure: $file"
    }
}

# 复用旧的 JIT 发布目录进行 Native AOT 发布时，可能会残留托管文件。
foreach ($file in @('Cafe.Launcher.dll', 'Cafe.Launcher.runtimeconfig.json', 'coreclr.dll')) {
    if (Test-Path -LiteralPath (Join-Path $PublishDir $file)) {
        throw "Windows Native AOT publish output contains '$file'. Republish into an empty directory."
    }
}

$library = Join-Path $PublishDir 'libmpv/win-x64/libmpv-2.dll'
if ((Get-FileHash -LiteralPath $library -Algorithm SHA256).Hash -ne $manifest.librarySha256) {
    throw 'Windows publish output contains an unexpected libmpv DLL (SHA-256 mismatch).'
}

# 动态库、来源说明与许可证文本必须随发布产物一起分发，包括使用 -SkipPublish 打包现有输出
# 或单独构建安装程序时。
foreach ($source in Get-ChildItem -LiteralPath (Join-Path $repository 'native/libmpv') -File) {
    $destination = Join-Path $PublishDir "libmpv/$($source.Name)"
    if (-not (Test-Path -LiteralPath $destination -PathType Leaf)) {
        throw "Windows publish output is missing libmpv disclosure: $($source.Name)"
    }
    if ((Get-FileHash -LiteralPath $destination -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256).Hash) {
        throw "Windows publish output contains an unexpected libmpv disclosure: $($source.Name)"
    }
}

Write-Host 'Windows publish output: launcher, updater, pinned libmpv and disclosures verified.'

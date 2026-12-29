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

# A stale JIT publish directory can retain managed files after an AOT publish.
foreach ($file in @('Cafe.Launcher.dll', 'Cafe.Launcher.runtimeconfig.json', 'coreclr.dll')) {
    if (Test-Path -LiteralPath (Join-Path $PublishDir $file)) {
        throw "Windows Native AOT publish output contains '$file'. Republish into an empty directory."
    }
}

$library = Join-Path $PublishDir 'libmpv/win-x64/libmpv-2.dll'
if ((Get-FileHash -LiteralPath $library -Algorithm SHA256).Hash -ne $manifest.librarySha256) {
    throw 'Windows publish output contains an unexpected libmpv DLL (SHA-256 mismatch).'
}

# The library, provenance and license texts must travel together, including when
# packaging an existing output with -SkipPublish or building an installer separately.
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

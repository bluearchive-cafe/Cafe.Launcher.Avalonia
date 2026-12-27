[CmdletBinding()]
param(
    [string]$Version = $env:INNO_SETUP_VERSION,
    [string]$TempDirectory = $env:RUNNER_TEMP
)

. "$PSScriptRoot/ScriptCommon.ps1"
$null = Initialize-RepoScript

if ([string]::IsNullOrWhiteSpace($Version)) {
    throw 'INNO_SETUP_VERSION or -Version is required.'
}

if ([string]::IsNullOrWhiteSpace($TempDirectory)) {
    $TempDirectory = [System.IO.Path]::GetTempPath()
}

$assetName = "innosetup-$Version-x64.exe"
$releaseTag = "is-$($Version.Replace('.', '_'))"
$installerPath = Join-Path $TempDirectory $assetName

gh release download $releaseTag `
    --repo jrsoftware/issrc `
    --pattern $assetName `
    --dir $TempDirectory `
    --clobber
if ($LASTEXITCODE -ne 0) {
    throw "Failed to download Inno Setup $Version."
}

gh release verify-asset $releaseTag $installerPath --repo jrsoftware/issrc
if ($LASTEXITCODE -ne 0) {
    throw "GitHub release attestation verification failed for $assetName."
}

$process = Start-Process -FilePath $installerPath `
    -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' `
    -Wait `
    -PassThru
if ($process.ExitCode -ne 0) {
    throw "Inno Setup installation failed with exit code $($process.ExitCode)."
}

$isccPath = Join-Path $env:ProgramFiles 'Inno Setup 7\ISCC.exe'
$installedVersion = (& $isccPath --version | Select-Object -First 1)
if ($LASTEXITCODE -ne 0 -or $installedVersion -notmatch '^7\.') {
    throw "Expected Inno Setup 7.x, found '$installedVersion'."
}

Write-Host "Using Inno Setup $installedVersion"

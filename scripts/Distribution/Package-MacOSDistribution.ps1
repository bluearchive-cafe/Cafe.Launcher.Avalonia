function Invoke-MacOSDistributionPackaging {
    param(
        [Parameter(Mandatory)] [string]$ScriptDir,
        [Parameter(Mandatory)] [string]$PublishRoot,
        [Parameter(Mandatory)] [string]$BundleRoot,
        [Parameter(Mandatory)] [string]$DistributionDir,
        [Parameter(Mandatory)] [string]$MacOSAssetsDir,
        [Parameter(Mandatory)] [string]$Tag,
        [Parameter(Mandatory)] [psobject]$Version,
        [Parameter(Mandatory)] [string]$SourceDateEpoch,
        [Parameter(Mandatory)] [bool]$IsUnixHost
    )

    $bundleParent = Join-Path $BundleRoot "osx-arm64"
    $appDirectory = Join-Path $bundleParent "Cafe Launcher.app"
    $contentsDir = Join-Path $appDirectory "Contents"
    $macOsDir = Join-Path $contentsDir "MacOS"
    $resourcesDir = Join-Path $contentsDir "Resources"
    [void][System.IO.Directory]::CreateDirectory($macOsDir)
    [void][System.IO.Directory]::CreateDirectory($resourcesDir)

    Copy-Item -Path (Join-Path $PublishRoot "osx-arm64/*") -Destination $macOsDir -Recurse -Force
    & (Join-Path $ScriptDir 'Restore-UnixVideoRuntime.ps1') -Rid 'osx-arm64' -OutputDirectory $macOsDir

    $plistTemplate = Get-Content -Raw -LiteralPath (Join-Path $MacOSAssetsDir "Info.plist")
    $plist = $plistTemplate.Replace("{VERSION}", $Version.VersionPrefix).Replace("{FILE_VERSION}", $Version.FileVersion)
    Write-Utf8NoBomFile -Path (Join-Path $contentsDir "Info.plist") -Content $plist

    $icnsSource = Join-Path $MacOSAssetsDir "app-icon.icns"
    if (Test-Path -LiteralPath $icnsSource) {
        Copy-Item -LiteralPath $icnsSource -Destination (Join-Path $resourcesDir "app-icon.icns") -Force
    }
    else {
        Write-Warning "installer/macos/app-icon.icns is missing; the bundle will have no Dock icon. Run scripts/New-AppIconAssets.ps1 to generate it."
    }

    if ($IsUnixHost) {
        Set-UnixExecutableBit -Paths @(
            (Join-Path $macOsDir "Cafe.Launcher"),
            (Join-Path $macOsDir "createdump")
        )

        $osxZipPath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_osx-arm64.zip"
        Push-Location $bundleParent
        try {
            if ($IsLinux) {
                Invoke-Checked "find" @("Cafe Launcher.app", "-exec", "touch", "-h", "-d", "@$SourceDateEpoch", "{}", "+") "Could not normalize macOS bundle timestamps."
            }
            $zipEntries = @(& find "Cafe Launcher.app" -print | Sort-Object)
            $zipEntries | & zip -X -y $osxZipPath -@
            if ($LASTEXITCODE -ne 0) {
                throw "zip failed for the macOS bundle."
            }
        }
        finally {
            Pop-Location
        }
    }
    else {
        Write-Warning "Non-Unix host: the macOS bundle is created without executable bits and falls back to Compress-Archive. Build the macOS archive from Linux/macOS for release (the release workflow does this)."
        $osxZipPath = Join-Path $DistributionDir "Cafe.Launcher_${Tag}_osx-arm64.zip"
        Compress-Archive -Path $appDirectory -DestinationPath $osxZipPath -Force
    }

    $caskPath = Join-Path $DistributionDir 'cafe-launcher.rb'
    $zipHash = (Get-FileHash -LiteralPath $osxZipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $cask = @"
cask "cafe-launcher" do
  version "$($Version.VersionPrefix)"
  sha256 "$zipHash"
  url "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia/releases/download/$Tag/Cafe.Launcher_${Tag}_osx-arm64.zip"
  name "Cafe Launcher"
  desc "Launcher for Blue Archive"
  homepage "https://github.com/bluearchive-cafe/Cafe.Launcher.Avalonia"
  depends_on :macos
  depends_on arch: :arm64
  depends_on formula: "mpv"
  app "Cafe Launcher.app"
end
"@
    Write-Utf8NoBomFile -Path $caskPath -Content ($cask + "`n")

    return @(
        [pscustomobject]@{ Rid = "osx-arm64"; Kind = "app-bundle-zip"; Path = $osxZipPath },
        [pscustomobject]@{ Rid = "osx-arm64"; Kind = "homebrew-cask"; Path = $caskPath }
    )
}

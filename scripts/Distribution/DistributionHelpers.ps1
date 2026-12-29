function Set-UnixExecutableBit {
    param(
        [Parameter(Mandatory)]
        [string[]]$Paths
    )

    foreach ($path in $Paths) {
        if (Test-Path -LiteralPath $path -PathType Leaf) {
            & chmod +x $path
            if ($LASTEXITCODE -ne 0) {
                throw "chmod +x failed for '$path'."
            }
        }
    }
}

function New-DeterministicZip {
    param(
        [Parameter(Mandatory)]
        [string]$SourceDirectory,
        [Parameter(Mandatory)]
        [string]$Destination,
        [Parameter(Mandatory)]
        [string]$SourceDateEpoch
    )

    Add-Type -AssemblyName System.IO.Compression.ZipFile
    Remove-Item -LiteralPath $Destination -Force -ErrorAction SilentlyContinue
    $archive = [System.IO.Compression.ZipFile]::Open($Destination, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $timestamp = [DateTimeOffset]::FromUnixTimeSeconds([long]$SourceDateEpoch)
        $files = Get-ChildItem -LiteralPath $SourceDirectory -File -Recurse | Sort-Object FullName
        foreach ($file in $files) {
            $entryName = [System.IO.Path]::GetRelativePath($SourceDirectory, $file.FullName).Replace('\', '/')
            $entry = $archive.CreateEntry($entryName, [System.IO.Compression.CompressionLevel]::Optimal)
            $entry.LastWriteTime = $timestamp
            $entryStream = $entry.Open()
            $fileStream = $file.OpenRead()
            try {
                $fileStream.CopyTo($entryStream)
            }
            finally {
                $fileStream.Dispose()
                $entryStream.Dispose()
            }
        }
    }
    finally {
        $archive.Dispose()
    }
}

function New-LinuxDesktopEntry {
    param(
        [Parameter(Mandatory)]
        [string]$LinuxAssetsDir,
        [Parameter(Mandatory)]
        [string]$ExecBlock,
        [Parameter(Mandatory)]
        [string]$Destination
    )

    # One desktop template holds the KDE/localized fields; only the command block
    # differs. Package installs run /usr/bin/cafe-launcher and declare TryExec so
    # the entry hides when the binary is gone; the AppImage has no binary on PATH
    # and must omit TryExec or the entry would always be hidden.
    $templatePath = Join-Path $LinuxAssetsDir "templates/cafe-launcher.desktop"
    $desktop = (Get-Content -Raw -Encoding UTF8 -LiteralPath $templatePath).Replace("{EXEC_BLOCK}", $ExecBlock)
    Write-Utf8NoBomFile -Path $Destination -Content $desktop
}

function New-LinuxPackageAssets {
    param(
        [Parameter(Mandatory)]
        [string]$LinuxAssetsDir,
        [Parameter(Mandatory)]
        [string]$PackageFormat,
        [Parameter(Mandatory)]
        [string]$Destination
    )

    # The deb, rpm and pacman wrappers and their desktop entry differ only in the
    # package-format marker, so all three are produced from one template pair
    # instead of three committed copies. The wrapper must be written with LF: a
    # CRLF #!/bin/sh lands in the package and the kernel cannot exec it.
    $templatesDir = Join-Path $LinuxAssetsDir "templates"
    [void][System.IO.Directory]::CreateDirectory($Destination)

    $wrapper = Get-Content -Raw -LiteralPath (Join-Path $templatesDir "cafe-launcher")
    $wrapper = $wrapper.Replace("{PACKAGE_FORMAT}", $PackageFormat).Replace("{APP_DIR}", "/opt/cafe-launcher")
    Write-Utf8NoBomFile -Path (Join-Path $Destination "cafe-launcher") -Content $wrapper
    New-LinuxDesktopEntry -LinuxAssetsDir $LinuxAssetsDir `
        -ExecBlock "Exec=cafe-launcher`nTryExec=cafe-launcher" `
        -Destination (Join-Path $Destination "cafe-launcher.desktop")

    Set-UnixExecutableBit -Paths @((Join-Path $Destination "cafe-launcher"))
}

function ConvertTo-LinuxUpstreamVersion {
    param(
        [Parameter(Mandatory)]
        [string]$Version
    )

    # SemVer permits hyphens inside prerelease identifiers, while RPM forbids
    # hyphens in Version and Debian treats the final hyphen as its revision
    # separator. Keep the first hyphen's ordering meaning and normalize any
    # remaining prerelease hyphens to dots for both package managers.
    $match = [regex]::Match(
        $Version,
        '^(?<core>[0-9]+\.[0-9]+\.[0-9]+)(?:-(?<prerelease>[0-9A-Za-z.-]+))?(?<metadata>\+[0-9A-Za-z.-]+)?$')
    if (-not $match.Success) {
        throw "Cannot convert non-SemVer version '$Version' to a Linux package version."
    }

    $converted = $match.Groups['core'].Value
    if ($match.Groups['prerelease'].Success) {
        $converted += '~' + $match.Groups['prerelease'].Value.Replace('-', '.')
    }
    if ($match.Groups['metadata'].Success) {
        $converted += $match.Groups['metadata'].Value.Replace('-', '.')
    }

    return $converted
}

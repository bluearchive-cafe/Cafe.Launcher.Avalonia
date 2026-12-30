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

    # 单个桌面入口模板保存了 KDE 与本地化字段，仅执行命令块不同：
    # 系统包安装会运行 /usr/bin/cafe-launcher 并声明 TryExec（二进制不存在时隐藏入口）；
    # AppImage 在 PATH 上没有对应二进制，必须省略 TryExec，否则入口会始终隐藏。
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

    # deb、rpm 和 pacman 的包装脚本及桌面入口仅在包格式标记上有差异，
    # 因此由同一对模板生成，避免维护三份提交副本。包装脚本必须使用 LF 换行：
    # 若包内混入 CRLF 的 #!/bin/sh，内核将无法执行。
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

    # SemVer 允许预发布标识符中含连字符，但 RPM 的 Version 禁止连字符，
    # Debian 则将最后一个连字符视为修订号分隔符。这里保留首个连字符的排序语义（转为 ~），
    # 并将剩余连字符归一化为点号以兼容两种包管理器。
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

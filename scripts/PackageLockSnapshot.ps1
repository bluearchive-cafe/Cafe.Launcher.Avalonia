# 在指定 RID 的还原前快照 packages.lock.json 的原始字节，并在之后恢复。
# 使用字节快照（而非 git restore）可保留调用方原本未提交的 lock 文件修改。

function Get-PackageLockFile {
    param([Parameter(Mandatory)][string[]]$RootDirectories)

    $files = foreach ($root in $RootDirectories) {
        if (-not (Test-Path -LiteralPath $root -PathType Container)) { continue }
        Get-ChildItem -LiteralPath $root -Recurse -Filter 'packages.lock.json' -File |
            Where-Object { $_.FullName -notmatch '[\\/](bin|obj)[\\/]' }
    }
    return @($files | Sort-Object -Property FullName -Unique)
}

function Save-PackageLockSnapshot {
    param([Parameter(Mandatory)][string[]]$RootDirectories)

    $snapshot = @{}
    foreach ($file in Get-PackageLockFile -RootDirectories $RootDirectories) {
        $snapshot[$file.FullName] = [IO.File]::ReadAllBytes($file.FullName)
    }
    return $snapshot
}

function Restore-PackageLockSnapshot {
    param([Parameter(Mandatory)][hashtable]$Snapshot)

    foreach ($path in $Snapshot.Keys) {
        $expected = $Snapshot[$path]
        $current = if (Test-Path -LiteralPath $path -PathType Leaf) {
            [IO.File]::ReadAllBytes($path)
        } else {
            $null
        }
        if ($null -ne $current -and [System.Linq.Enumerable]::SequenceEqual([byte[]]$current, [byte[]]$expected)) {
            continue
        }
        [IO.File]::WriteAllBytes($path, [byte[]]$expected)
    }
}

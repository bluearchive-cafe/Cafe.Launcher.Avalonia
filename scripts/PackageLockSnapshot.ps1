# Snapshots packages.lock.json bytes before a RID-specific restore and restores them afterwards.
# Byte snapshots (rather than git restore) preserve any uncommitted lock edits the caller already had.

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

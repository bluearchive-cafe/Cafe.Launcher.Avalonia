param(
    [string]$OutputDirectory,
    [string]$LibMpvPath,
    [string]$VideoPath,
    [ValidateRange(6, 30)] [int]$Cycles = 8,
    [ValidateRange(0, 1800)] [int]$SteadySeconds = 180,
    [double]$MaxRetainedGrowthMB = 32,
    [double]$MaxRetainedGpuGrowthMB = 32,
    [switch]$ExerciseSettings,
    [string]$HeapDumpToolPath,
    [switch]$ContinueAfterMemoryFailure
)

$ErrorActionPreference = 'Stop'
$repository = Split-Path $PSScriptRoot -Parent
if (-not $IsWindows) { throw 'Requires Windows x64 and GPU process-memory counters.' }
if (-not $OutputDirectory) { $OutputDirectory = Join-Path $repository '.artifacts/video-background/retention' }
if (-not $VideoPath) { $VideoPath = Join-Path $repository '.artifacts/video-background/test-1080p30.mp4' }
$VideoPath = (Resolve-Path -LiteralPath $VideoPath).Path
$OutputDirectory = Join-Path ([IO.Path]::GetFullPath($OutputDirectory)) ([Guid]::NewGuid().ToString('N'))
$build = Join-Path $repository '.artifacts/video-retention-build'
dotnet build "$repository/src/Cafe.Launcher/Cafe.Launcher.csproj" -c Debug -p:VideoRetentionTest=true --artifacts-path $build
if ($LASTEXITCODE -ne 0) { throw 'Video retention test build failed.' }
$app = Join-Path $build 'bin/Cafe.Launcher/debug'
$runtime = Join-Path $app 'libmpv/win-x64/libmpv-2.dll'
if ($LibMpvPath -and (Get-FileHash -LiteralPath $LibMpvPath).Hash -ne (Get-FileHash -LiteralPath $runtime).Hash) {
    throw 'Bundled runtime differs from the requested runtime.'
}
$dataRoot = Join-Path $OutputDirectory 'userdata'
New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
Write-Host "Video test output: $OutputDirectory"
# Seed an isolated fixture with the current version so the setup wizard does not cover the player.
$agreement = Get-Content -LiteralPath "$repository/src/Cafe.Launcher.Core/Constants/LauncherAgreement.cs" -Raw
if ($agreement -notmatch 'const string CurrentVersion = "([^"]+)"') { throw 'Missing test fixture agreement version.' }
@{
    acceptedAgreementVersion = $Matches[1]
    language = 'en'; backgroundSource = 'custom'; customBackgroundPath = $VideoPath
    motionMode = 'full'; enableStartupUpdateCheck = $false
} | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $dataRoot 'settings.json') -Encoding utf8
$start = [Diagnostics.ProcessStartInfo]::new((Join-Path $app 'Cafe.Launcher.exe'))
$start.UseShellExecute = $false
$start.Environment['CAFE_LAUNCHER_TEST_USER_DATA_DIRECTORY'] = $dataRoot
$start.Environment['CAFE_VIDEO_TEST_OUTPUT'] = $OutputDirectory
$start.Environment['CAFE_VIDEO_TEST_FILE'] = $VideoPath
$sampleFile = Join-Path $OutputDirectory 'samples.csv'
$commandFile = Join-Path $OutputDirectory 'samples.command'
$ackFile = Join-Path $OutputDirectory 'samples.ack'
$sequence = 0
$probeProcess = $null

function Read-LatestSample {
    $rows = @(Import-Csv -LiteralPath $sampleFile)
    if ($rows.Count -eq 0) { throw 'No player samples.' }
    return $rows[-1]
}

function Send-ProbeCommand([string]$Command) {
    $script:sequence++
    $message = "$script:sequence|$Command"
    [IO.File]::WriteAllText("$commandFile.tmp", $message)
    [IO.File]::Move("$commandFile.tmp", $commandFile)
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    do {
        if ($probeProcess.HasExited) {
            if ($Command -eq 'close' -and $probeProcess.ExitCode -eq 0) { return }
            throw "Video test exited while executing $Command (exit code $($probeProcess.ExitCode))."
        }
        if ((Test-Path -LiteralPath $ackFile) -and (Get-Content -LiteralPath $ackFile -Raw) -eq $message) { return }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    throw "Video test command timed out: $Command"
}

function Wait-ProbeSeconds([double]$Seconds, [switch]$RequirePlayback) {
    $startSeconds = [double](Read-LatestSample).seconds
    $deadline = [DateTime]::UtcNow.AddSeconds($Seconds + 15)
    do {
        if ($probeProcess.HasExited) { throw 'Video test exited during sampling.' }
        $latest = Read-LatestSample
        # A delayed UI tick can leave a single empty sample even during playback.
        if ([double]$latest.seconds -ge $startSeconds + $Seconds -and
            (-not $RequirePlayback -or ([int]$latest.player_live -eq 1 -and
                [int]$latest.renderer_live -eq 1 -and $latest.playback_paused -eq 'False' -and
                [double]$latest.frames_per_second -gt 0))) {
            return $latest
        }
        Start-Sleep -Milliseconds 250
    } while ([DateTime]::UtcNow -lt $deadline)
    if ($RequirePlayback) {
        throw "No active playback after $($released.Count) releases. Window active: $($latest.window_active), paused: $($latest.playback_paused)."
    }
    throw 'Video test sample clock stopped.'
}

function Assert-Released($Sample) {
    if ([int]$Sample.player_live -ne 0 -or [int]$Sample.renderer_live -ne 0 -or [int]$Sample.arena_blocks -ne 0) {
        throw 'Video release left owned native resources alive.'
    }
}

try {
    $probeProcess = [Diagnostics.Process]::Start($start)
    $readyDeadline = [DateTime]::UtcNow.AddSeconds(30)
    while (-not (Test-Path -LiteralPath $sampleFile) -or @(Import-Csv -LiteralPath $sampleFile).Count -lt 2) {
        if ($probeProcess.HasExited -or [DateTime]::UtcNow -gt $readyDeadline) { throw 'Video test did not become ready.' }
        Start-Sleep -Milliseconds 250
    }
    $null = Wait-ProbeSeconds 10
    $released = [Collections.Generic.List[object]]::new()
    for ($cycle = 1; $cycle -le $Cycles; $cycle++) {
        if ($cycle -gt 1) { Send-ProbeCommand 'recreate' }
        $null = Wait-ProbeSeconds 4 -RequirePlayback
        if ($ExerciseSettings -and $cycle % 2 -eq 0) { Send-ProbeCommand 'save' }
        Send-ProbeCommand 'release'
        if ($ExerciseSettings) {
            if ($cycle % 2 -eq 0) {
                Send-ProbeCommand 'discard'
                $null = Wait-ProbeSeconds 4 -RequirePlayback
                Send-ProbeCommand 'release'
            }
            else { Send-ProbeCommand 'save' }
        }
        $null = Wait-ProbeSeconds 2
        Send-ProbeCommand 'gc'
        $row = Wait-ProbeSeconds 2
        Assert-Released $row
        $gpu = @(Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory |
            Where-Object Name -like "pid_$($probeProcess.Id)_*")
        if ($gpu.Count -eq 0) { throw 'GPU process-memory counters are unavailable; retention is unverified.' }
        $entry = [pscustomobject]@{
            cycle = $cycle
            private_mb = [double]$row.private_mb
            managed_mb = [double]$row.gc_total_memory_mb
            gc_committed_mb = [double]$row.gc_committed_mb
            handles = [int]$row.process_handles
            gpu_dedicated_mb = ($gpu | Measure-Object DedicatedUsage -Sum).Sum / 1MB
            player_live = [int]$row.player_live
            renderer_live = [int]$row.renderer_live
            arena_blocks = [int]$row.arena_blocks
        }
        $released.Add($entry)
        $released | Export-Csv -LiteralPath (Join-Path $OutputDirectory 'released.csv') -Encoding utf8
        Write-Host ($entry | ConvertTo-Json -Compress)
        if ($HeapDumpToolPath -and ($cycle -eq 2 -or $cycle -eq $Cycles)) {
            $dumpPath = Join-Path $OutputDirectory "cycle-$cycle.gcdump"
            & $HeapDumpToolPath collect --process-id $probeProcess.Id --output $dumpPath --timeout 30
            if ($LASTEXITCODE -ne 0) { throw 'GC dump collection failed.' }
            & $HeapDumpToolPath report $dumpPath | Set-Content -LiteralPath "$dumpPath.txt" -Encoding utf8
            if ($LASTEXITCODE -ne 0) { throw 'GC dump report failed.' }
        }
    }
    # Discard two allocator/device warm-up cycles; compare windows, not individual noisy endpoints.
    $stable = @($released | Select-Object -Skip 2)
    $growth = ($stable | Select-Object -Last 2 | Measure-Object private_mb -Average).Average `
        - ($stable | Select-Object -First 2 | Measure-Object private_mb -Average).Average
    $gpuGrowth = ($stable | Select-Object -Last 2 | Measure-Object gpu_dedicated_mb -Average).Average `
        - ($stable | Select-Object -First 2 | Measure-Object gpu_dedicated_mb -Average).Average
    $result = [ordered]@{
        ExerciseSettings = [bool]$ExerciseSettings
        RuntimeSha256 = (Get-FileHash -LiteralPath $runtime -Algorithm SHA256).Hash
        Cycles = $Cycles
        RetainedPrivateGrowthMB = [Math]::Round($growth, 3)
        MaxRetainedGrowthMB = $MaxRetainedGrowthMB
        RetainedGpuGrowthMB = [Math]::Round($gpuGrowth, 3)
        MaxRetainedGpuGrowthMB = $MaxRetainedGpuGrowthMB
        NativeResourcesReleasedEveryCycle = $true
        MemoryBoundsPassed = $growth -le $MaxRetainedGrowthMB -and $gpuGrowth -le $MaxRetainedGpuGrowthMB
        Passed = $false
    }
    $result | ConvertTo-Json | Tee-Object -FilePath (Join-Path $OutputDirectory 'retention-result.json')
    if (-not $result.MemoryBoundsPassed -and -not $ContinueAfterMemoryFailure) {
        throw 'Repeated release/recreate retained too much private or GPU memory.'
    }
    if ($SteadySeconds -gt 0) {
        Send-ProbeCommand 'recreate'
        $null = Wait-ProbeSeconds 10
        Send-ProbeCommand 'gc'
        $steadyStart = Wait-ProbeSeconds 2 -RequirePlayback
        $null = Wait-ProbeSeconds $SteadySeconds
        $interruptions = Import-Csv -LiteralPath $sampleFile | Where-Object {
            [double]$_.seconds -ge [double]$steadyStart.seconds -and $_.playback_paused -ne 'False'
        }
        if ($interruptions) { throw 'Steady playback was interrupted. Keep the test window in the foreground.' }
        Send-ProbeCommand 'gc'
        $steadyEnd = Wait-ProbeSeconds 2 -RequirePlayback
        [ordered]@{ Start = $steadyStart; End = $steadyEnd } | ConvertTo-Json -Depth 4 |
            Set-Content -LiteralPath (Join-Path $OutputDirectory 'steady-result.json') -Encoding utf8
        Send-ProbeCommand 'release'
        $null = Wait-ProbeSeconds 2
        Send-ProbeCommand 'gc'
        $postSteady = Wait-ProbeSeconds 2
        Assert-Released $postSteady
        $postSteady | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $OutputDirectory 'post-steady-release.json') -Encoding utf8
    }
    Send-ProbeCommand 'close'
    if (-not $probeProcess.WaitForExit(15000)) { throw 'Video test failed to close cleanly.' }
    if ($probeProcess.ExitCode -ne 0) { throw "Video test exited with code $($probeProcess.ExitCode)." }
    $result.ExitCode = $probeProcess.ExitCode
    $result.Passed = $result.MemoryBoundsPassed
    $result | ConvertTo-Json | Tee-Object -FilePath (Join-Path $OutputDirectory 'retention-result.json')
    if (-not $result.Passed) { throw 'Memory bounds failed; post-failure observations were recorded without relaxing the gate.' }
}
finally {
    if ($probeProcess) {
        if (-not $probeProcess.HasExited) { $probeProcess.Kill(); $probeProcess.WaitForExit() }
        $probeProcess.Dispose()
    }
}

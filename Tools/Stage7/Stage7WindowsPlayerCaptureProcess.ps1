. (Join-Path $PSScriptRoot 'Stage7Json.ps1')

function Read-Stage7SnapshotProgressForWatchdog {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Path
    )

    $shareMode = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
    $stream = [IO.File]::Open(
        $Path,
        [IO.FileMode]::Open,
        [IO.FileAccess]::Read,
        $shareMode)
    try {
        $encoding = [Text.UTF8Encoding]::new($false, $true)
        $reader = [IO.StreamReader]::new($stream, $encoding, $true, 1024, $true)
        try {
            $progressJson = $reader.ReadToEnd()
        }
        finally {
            $reader.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }

    return ConvertFrom-Stage7Json -Json $progressJson
}

function Invoke-PlayerCapture {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$ExecutablePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$StandardOutputPath,
        [Parameter(Mandatory = $true)][string]$StandardErrorPath,
        [Parameter(Mandatory = $true)][string]$SnapshotProgressPath,
        [Parameter(Mandatory = $true)][string]$SnapshotTimeoutReportPath,
        [Parameter(Mandatory = $true)][int]$Timeout,
        [Parameter(Mandatory = $true)][int]$SnapshotTimeout,
        [ValidateNotNullOrEmpty()][string]$ExpectedCaptureMode = 'production',
        [string[]]$ExpectedSnapshotNames = @(
            'memory-steady.snap',
            'memory-peak.snap',
            'memory-after-shutdown.snap'
        )
    )

    if ($ExpectedSnapshotNames.Count -lt 1 -or
        @($ExpectedSnapshotNames | Where-Object { [string]::IsNullOrWhiteSpace($_) }).Count -gt 0 -or
        @($ExpectedSnapshotNames | Sort-Object -Unique).Count -ne $ExpectedSnapshotNames.Count) {
        throw '阶段7 Player 快照期望名称必须是非空且不重复的有序列表。'
    }

    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $ExecutablePath
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    $startInfo.CreateNoWindow = $true
    foreach ($argument in $Arguments) {
        [void]$startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    $processStarted = $false
    $standardOutput = $null
    $standardError = $null
    $processStopwatch = $null
    $observedSnapshotKey = ''
    $snapshotStopwatch = $null
    $snapshotInitialAgeSeconds = 0.0
    try {
        if (-not $process.Start()) {
            throw 'Windows Player 无法启动。'
        }

        $processStarted = $true
        $standardOutput = $process.StandardOutput.ReadToEndAsync()
        $standardError = $process.StandardError.ReadToEndAsync()
        $processStopwatch = [Diagnostics.Stopwatch]::StartNew()
        while (-not $process.WaitForExit(1000)) {
            $now = [DateTimeOffset]::UtcNow
            if ($processStopwatch.Elapsed.TotalSeconds -gt $Timeout) {
                $process.Kill($true)
                $process.WaitForExit()
                throw "Windows Player 采集超过 $Timeout 秒仍未退出。"
            }

            if (-not (Test-Path -LiteralPath $SnapshotProgressPath -PathType Leaf)) {
                continue
            }

            $progress = $null
            try {
                $progress = Read-Stage7SnapshotProgressForWatchdog -Path $SnapshotProgressPath
            }
            catch {
                $progress = $null
            }
            if ($null -eq $progress -or
                [string]$progress.schemaVersion -cne '4') {
                continue
            }
            if ([string]$progress.state -cne 'started') {
                $observedSnapshotKey = ''
                $snapshotStopwatch = $null
                $snapshotInitialAgeSeconds = 0.0
                continue
            }

            $sequence = [int]$progress.sequence
            if ([string]::IsNullOrWhiteSpace([string]$progress.captureId) -or
                [string]$progress.captureMode -cne $ExpectedCaptureMode -or
                $sequence -lt 1 -or
                $sequence -gt $ExpectedSnapshotNames.Count -or
                [string]$progress.snapshot -cne $ExpectedSnapshotNames[$sequence - 1]) {
                throw '阶段7 Player 快照进度的采集身份、序号或名称无效。'
            }

            $startedUtc = ConvertTo-Stage7DateTimeOffset `
                -Value $progress.startedUtc `
                -Description '阶段7 Player 快照进度 startedUtc'
            $snapshotKey =
                "$([string]$progress.captureId)|$sequence|$([string]$progress.snapshot)|" +
                $startedUtc.ToUniversalTime().ToString('O')
            if ($snapshotKey -cne $observedSnapshotKey) {
                $observedSnapshotKey = $snapshotKey
                $snapshotInitialAgeSeconds = [Math]::Max(
                    0.0,
                    ($now - $startedUtc).TotalSeconds)
                $snapshotStopwatch = [Diagnostics.Stopwatch]::StartNew()
            }

            $snapshotElapsedSeconds =
                $snapshotInitialAgeSeconds + $snapshotStopwatch.Elapsed.TotalSeconds
            if ($snapshotElapsedSeconds -le $SnapshotTimeout) {
                continue
            }

            $process.Kill($true)
            $process.WaitForExit()
            $snapshotDirectory = Split-Path -Parent $SnapshotProgressPath
            $partialSnapshotPath = [IO.Path]::ChangeExtension(
                (Join-Path $snapshotDirectory ([string]$progress.snapshot)),
                '.tmpsnap')
            $partialSnapshotExists = Test-Path -LiteralPath $partialSnapshotPath -PathType Leaf
            $partialSnapshotBytes = 0L
            $partialSnapshotLastWriteUtc = ''
            $partialSnapshotSha256 = ''
            $partialSnapshotFooterHex = ''
            if ($partialSnapshotExists) {
                $partialItem = Get-Item -LiteralPath $partialSnapshotPath
                $partialSnapshotBytes = [long]$partialItem.Length
                $partialSnapshotLastWriteUtc = $partialItem.LastWriteTimeUtc.ToString('O')
                if ($partialSnapshotBytes -gt 0L) {
                    $partialSnapshotSha256 =
                        (Get-FileHash -LiteralPath $partialSnapshotPath -Algorithm SHA256).Hash.ToLowerInvariant()
                }
                if ($partialSnapshotBytes -ge 4L) {
                    $stream = [IO.File]::OpenRead($partialSnapshotPath)
                    try {
                        [void]$stream.Seek(-4L, [IO.SeekOrigin]::End)
                        $footerBytes = [byte[]]::new(4)
                        if ($stream.Read($footerBytes, 0, $footerBytes.Length) -eq $footerBytes.Length) {
                            $partialSnapshotFooterHex =
                                [Convert]::ToHexString($footerBytes).ToLowerInvariant()
                        }
                    }
                    finally {
                        $stream.Dispose()
                    }
                }
            }
            [ordered]@{
                schemaVersion = 1
                captureId = [string]$progress.captureId
                captureMode = [string]$progress.captureMode
                sequence = $sequence
                snapshot = [string]$progress.snapshot
                state = 'timed-out'
                timeoutSeconds = $SnapshotTimeout
                initialUtcAgeSeconds = $snapshotInitialAgeSeconds
                monotonicObservedSeconds = $snapshotStopwatch.Elapsed.TotalSeconds
                elapsedSeconds = $snapshotElapsedSeconds
                partialSnapshotPath = $partialSnapshotPath
                partialSnapshotExists = $partialSnapshotExists
                partialSnapshotBytes = $partialSnapshotBytes
                partialSnapshotLastWriteUtc = $partialSnapshotLastWriteUtc
                partialSnapshotSha256 = $partialSnapshotSha256
                partialSnapshotFooterHex = $partialSnapshotFooterHex
                playerProcessId = $process.Id
                startedUtc = $startedUtc.ToString('O')
                detectedUtc = $now.ToString('O')
            } | ConvertTo-Json -Depth 4 |
                Set-Content -LiteralPath $SnapshotTimeoutReportPath -Encoding UTF8
            throw "Memory Profiler 快照 $([string]$progress.snapshot) 超过 $SnapshotTimeout 秒仍未完成，已终止本轮 Player。"
        }

        $standardOutput.GetAwaiter().GetResult() | Set-Content -LiteralPath $StandardOutputPath -Encoding UTF8
        $standardError.GetAwaiter().GetResult() | Set-Content -LiteralPath $StandardErrorPath -Encoding UTF8
        if ($process.ExitCode -ne 0) {
            throw "Windows Player 采集失败，退出码：$($process.ExitCode)。"
        }
    }
    finally {
        try {
            if ($processStarted -and -not $process.HasExited) {
                $process.Kill($true)
                $process.WaitForExit()
            }
        }
        catch {
            Write-Warning "阶段7 Player 异常清理未能确认进程树已退出：$($_.Exception.Message)"
        }
        finally {
            $process.Dispose()
        }
    }
}

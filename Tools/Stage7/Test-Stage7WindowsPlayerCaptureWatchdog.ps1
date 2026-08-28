[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot 'Stage7WindowsPlayerCaptureProcess.ps1')

function Assert-NoReparsePointOnExistingPath {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Boundary
    )

    $resolvedBoundary = [IO.Path]::GetFullPath($Boundary).TrimEnd([char[]]@('\', '/'))
    $resolvedPath = [IO.Path]::GetFullPath($Path).TrimEnd([char[]]@('\', '/'))
    $boundaryPrefix = $resolvedBoundary + [IO.Path]::DirectorySeparatorChar
    if ($resolvedPath -cne $resolvedBoundary -and
        -not $resolvedPath.StartsWith($boundaryPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "阶段7看门狗测试路径越过允许边界：$resolvedPath。"
    }

    $cursor = $resolvedPath
    while ($true) {
        if (Test-Path -LiteralPath $cursor) {
            $item = Get-Item -LiteralPath $cursor -Force
            if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "阶段7看门狗测试拒绝使用重解析点路径：$cursor。"
            }
        }

        if ([string]::Equals($cursor, $resolvedBoundary, [StringComparison]::OrdinalIgnoreCase)) {
            break
        }

        $parent = [IO.Directory]::GetParent($cursor)
        if ($null -eq $parent) {
            throw "阶段7看门狗测试路径无法回溯到允许边界：$resolvedPath。"
        }
        $cursor = $parent.FullName.TrimEnd([char[]]@('\', '/'))
    }
}

function ConvertTo-SingleQuotedPowerShellLiteral {
    param([Parameter(Mandatory = $true)][string]$Value)

    return "'" + $Value.Replace("'", "''") + "'"
}

function Wait-TestProcessExit {
    param(
        [Parameter(Mandatory = $true)][int]$ProcessId,
        [Parameter(Mandatory = $true)][int]$TimeoutMilliseconds
    )

    $stopwatch = [Diagnostics.Stopwatch]::StartNew()
    while ($stopwatch.ElapsedMilliseconds -lt $TimeoutMilliseconds) {
        if ($null -eq (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) {
            return $true
        }
        Start-Sleep -Milliseconds 50
    }

    return $null -eq (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)
}

function Stop-TestOwnedProcessTree {
    param(
        [Parameter(Mandatory = $true)][int]$ProcessId,
        [Parameter(Mandatory = $true)][string]$ExpectedExecutablePath,
        [Parameter(Mandatory = $true)][DateTimeOffset]$NotBeforeUtc
    )

    $process = Get-Process -Id $ProcessId -ErrorAction SilentlyContinue
    if ($null -eq $process) {
        return
    }

    try {
        if (-not [string]::Equals(
                [IO.Path]::GetFullPath($process.Path),
                [IO.Path]::GetFullPath($ExpectedExecutablePath),
                [StringComparison]::OrdinalIgnoreCase) -or
            [DateTimeOffset]$process.StartTime -lt $NotBeforeUtc) {
            throw "拒绝终止身份不匹配的阶段7看门狗测试进程：$ProcessId。"
        }

        $process.Kill($true)
        $process.WaitForExit()
    }
    finally {
        $process.Dispose()
    }
}

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$allowedRoot = Join-Path $resolvedProject 'Artifacts\Stage7\WatchdogSelfTest'
Assert-NoReparsePointOnExistingPath -Path $allowedRoot -Boundary $resolvedProject
if (-not (Test-Path -LiteralPath $allowedRoot)) {
    New-Item -ItemType Directory -Path $allowedRoot | Out-Null
}
Assert-NoReparsePointOnExistingPath -Path $allowedRoot -Boundary $resolvedProject
$testDirectory = Join-Path $allowedRoot ([Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $testDirectory | Out-Null

$primaryFailure = $null
$parentProcessId = 0
$childProcessId = 0
$futureProcessId = 0
$timeoutReportPath = ''
$futureTimeoutReportPath = ''
$childPidPath = ''
$pwshPath = Join-Path $PSHOME 'pwsh.exe'
$testStartedUtc = [DateTimeOffset]::UtcNow
try {
    try {
        $legacyIsoTimestamp = '2026-08-27T15:03:01.5154928+00:00'
        $legacyParsedTimestamp =
            (('{"value":"' + $legacyIsoTimestamp + '"}') | ConvertFrom-Json).value
        if ($legacyParsedTimestamp -isnot [DateTime]) {
            throw '阶段7 JSON 兼容自测未覆盖 PowerShell 默认的 DateTime 自动转换分支。'
        }
        $legacyNormalizedTimestamp = ConvertTo-Stage7DateTimeOffset `
            -Value $legacyParsedTimestamp `
            -Description '旧版 PowerShell 自动日期转换结果'
        $expectedLegacyTimestamp = [DateTimeOffset]::ParseExact(
            $legacyIsoTimestamp,
            'O',
            [Globalization.CultureInfo]::InvariantCulture)
        if ($legacyNormalizedTimestamp.ToUniversalTime() -ne $expectedLegacyTimestamp.ToUniversalTime()) {
            throw '阶段7 JSON 时间兼容层没有保留 PowerShell 自动日期转换后的绝对时刻。'
        }

        $replaceTargetPath = Join-Path $testDirectory 'replace-target.json'
        $replaceTempPath = Join-Path $testDirectory 'replace-temp.json'
        $replaceBackupPath = Join-Path $testDirectory 'replace-backup.json'
        $oldProgressJson = '{"schemaVersion":"4","state":"started","sequence":1}'
        $newProgressJson = '{"schemaVersion":"4","state":"completed","sequence":1}'
        [IO.File]::WriteAllText($replaceTargetPath, $oldProgressJson)
        [IO.File]::WriteAllText($replaceTempPath, $newProgressJson)
        $replaceShareMode = [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete
        $replaceStream = [IO.File]::Open(
            $replaceTargetPath,
            [IO.FileMode]::Open,
            [IO.FileAccess]::Read,
            $replaceShareMode)
        try {
            $replaceReader = [IO.StreamReader]::new($replaceStream)
            try {
                [IO.File]::Replace($replaceTempPath, $replaceTargetPath, $replaceBackupPath)
                $replacedOldProgress = ConvertFrom-Stage7Json -Json $replaceReader.ReadToEnd()
            }
            finally {
                $replaceReader.Dispose()
            }
        }
        finally {
            $replaceStream.Dispose()
        }
        $replacedNewProgress =
            Read-Stage7SnapshotProgressForWatchdog -Path $replaceTargetPath
        if ([string]$replacedOldProgress.schemaVersion -cne '4' -or
            [string]$replacedOldProgress.state -cne 'started' -or
            [string]$replacedNewProgress.schemaVersion -cne '4' -or
            [string]$replacedNewProgress.state -cne 'completed') {
            throw '阶段7看门狗共享读取期间的快照进度原子替换没有保留完整的新旧 JSON。'
        }

        $progressPath = Join-Path $testDirectory 'snapshot-progress.json'
        $timeoutReportPath = Join-Path $testDirectory 'snapshot-timeout.json'
        $childPidPath = Join-Path $testDirectory 'child.pid'
        [ordered]@{
            schemaVersion = '4'
            captureId = [Convert]::ToBase64String([Guid]::NewGuid().ToByteArray())
            captureMode = 'production'
            sequence = 3
            snapshot = 'memory-after-shutdown.snap'
            state = 'started'
            startedUtc = [DateTimeOffset]::UtcNow.AddSeconds(-5.0).ToString('O')
            completedUtc = ''
        } | ConvertTo-Json -Depth 4 |
            Set-Content -LiteralPath $progressPath -Encoding UTF8
        $partialSnapshotPath = Join-Path $testDirectory 'memory-after-shutdown.tmpsnap'
        [IO.File]::WriteAllBytes($partialSnapshotPath, [byte[]](1, 2, 3, 4, 5, 6, 7, 8))

        $pwshLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value $pwshPath
        $childPidLiteral = ConvertTo-SingleQuotedPowerShellLiteral -Value $childPidPath
        $parentCommand = @"
`$child = Start-Process -FilePath $pwshLiteral -ArgumentList @('-NoProfile', '-Command', 'Start-Sleep -Seconds 30') -PassThru -WindowStyle Hidden
[IO.File]::WriteAllText($childPidLiteral, [string]`$child.Id)
Start-Sleep -Seconds 30
"@

        $stopwatch = [Diagnostics.Stopwatch]::StartNew()
        $caught = $null
        try {
            Invoke-PlayerCapture `
                -ExecutablePath $pwshPath `
                -Arguments @('-NoProfile', '-Command', $parentCommand) `
                -StandardOutputPath (Join-Path $testDirectory 'parent.stdout.log') `
                -StandardErrorPath (Join-Path $testDirectory 'parent.stderr.log') `
                -SnapshotProgressPath $progressPath `
                -SnapshotTimeoutReportPath $timeoutReportPath `
                -Timeout 10 `
                -SnapshotTimeout 1
        }
        catch {
            $caught = $_
        }
        finally {
            $stopwatch.Stop()
        }

        if ($null -eq $caught -or
            $caught.Exception.Message -notmatch 'memory-after-shutdown\.snap.*超过 1 秒' -or
            $stopwatch.Elapsed.TotalSeconds -gt 8.0 -or
            -not (Test-Path -LiteralPath $timeoutReportPath -PathType Leaf) -or
            -not (Test-Path -LiteralPath $childPidPath -PathType Leaf)) {
            throw '阶段7快照看门狗没有在限定时间内终止模拟挂起进程树并生成超时报告。'
        }

        $timeoutReportJson = Get-Content -LiteralPath $timeoutReportPath -Raw -Encoding UTF8
        $timeoutReport = ConvertFrom-Stage7Json -Json $timeoutReportJson
        $parentProcessId = [int]$timeoutReport.playerProcessId
        $childProcessId = [int](Get-Content -LiteralPath $childPidPath -Raw -Encoding UTF8)
        if ([string]$timeoutReport.schemaVersion -cne '1' -or
            [string]$timeoutReport.captureMode -cne 'production' -or
            [int]$timeoutReport.sequence -ne 3 -or
            [string]$timeoutReport.snapshot -cne 'memory-after-shutdown.snap' -or
            [string]$timeoutReport.state -cne 'timed-out' -or
            [int]$timeoutReport.timeoutSeconds -ne 1 -or
            [double]$timeoutReport.initialUtcAgeSeconds -le 1.0 -or
            [double]$timeoutReport.monotonicObservedSeconds -lt 0.0 -or
            [double]$timeoutReport.elapsedSeconds -le 1.0 -or
            $timeoutReport.partialSnapshotExists -isnot [bool] -or
            -not [bool]$timeoutReport.partialSnapshotExists -or
            [string]$timeoutReport.partialSnapshotPath -cne $partialSnapshotPath -or
            [long]$timeoutReport.partialSnapshotBytes -ne 8L -or
            [string]$timeoutReport.partialSnapshotSha256 -cnotmatch '^[0-9a-f]{64}$' -or
            [string]$timeoutReport.partialSnapshotFooterHex -cne '05060708' -or
            $parentProcessId -le 0 -or
            $childProcessId -le 0 -or
            $parentProcessId -eq $childProcessId) {
            throw '阶段7快照看门狗超时报告或父子进程身份字段不完整。'
        }

        if (-not (Wait-TestProcessExit -ProcessId $parentProcessId -TimeoutMilliseconds 5000) -or
            -not (Wait-TestProcessExit -ProcessId $childProcessId -TimeoutMilliseconds 5000)) {
            throw '阶段7快照看门狗返回后模拟挂起的父进程或孙进程仍然存活。'
        }

        $futureProgressPath = Join-Path $testDirectory 'future-snapshot-progress.json'
        $futureTimeoutReportPath = Join-Path $testDirectory 'future-snapshot-timeout.json'
        [ordered]@{
            schemaVersion = '4'
            captureId = [Convert]::ToBase64String([Guid]::NewGuid().ToByteArray())
            captureMode = 'production'
            sequence = 1
            snapshot = 'memory-steady.snap'
            state = 'started'
            startedUtc = [DateTimeOffset]::UtcNow.AddHours(1.0).ToString('O')
            completedUtc = ''
        } | ConvertTo-Json -Depth 4 |
            Set-Content -LiteralPath $futureProgressPath -Encoding UTF8

        $futureStopwatch = [Diagnostics.Stopwatch]::StartNew()
        $futureCaught = $null
        try {
            Invoke-PlayerCapture `
                -ExecutablePath $pwshPath `
                -Arguments @('-NoProfile', '-Command', 'Start-Sleep -Seconds 30') `
                -StandardOutputPath (Join-Path $testDirectory 'future.stdout.log') `
                -StandardErrorPath (Join-Path $testDirectory 'future.stderr.log') `
                -SnapshotProgressPath $futureProgressPath `
                -SnapshotTimeoutReportPath $futureTimeoutReportPath `
                -Timeout 10 `
                -SnapshotTimeout 1
        }
        catch {
            $futureCaught = $_
        }
        finally {
            $futureStopwatch.Stop()
        }

        if ($null -eq $futureCaught -or
            $futureCaught.Exception.Message -notmatch 'memory-steady\.snap.*超过 1 秒' -or
            $futureStopwatch.Elapsed.TotalSeconds -gt 8.0 -or
            -not (Test-Path -LiteralPath $futureTimeoutReportPath -PathType Leaf)) {
            throw '阶段7快照看门狗没有用单调时间终止墙上时钟位于未来的模拟挂起进程。'
        }
        $futureReportJson =
            Get-Content -LiteralPath $futureTimeoutReportPath -Raw -Encoding UTF8
        $futureReport = ConvertFrom-Stage7Json -Json $futureReportJson
        $futureProcessId = [int]$futureReport.playerProcessId
        if ([int]$futureReport.sequence -ne 1 -or
            [string]$futureReport.snapshot -cne 'memory-steady.snap' -or
            [Math]::Abs([double]$futureReport.initialUtcAgeSeconds) -gt 0.001 -or
            [double]$futureReport.monotonicObservedSeconds -lt 1.0 -or
            [double]$futureReport.elapsedSeconds -lt 1.0 -or
            $futureProcessId -le 0 -or
            -not (Wait-TestProcessExit -ProcessId $futureProcessId -TimeoutMilliseconds 5000)) {
            throw '阶段7快照看门狗的未来 UTC 单调超时报告或进程终止证据无效。'
        }

        Write-Output '[FRAMEWORK_STAGE7_WATCHDOG_SELF_TEST_READY] 原子替换、ISO 时间、单调硬超时与真实父子进程树终止均通过。'
    }
    catch {
        $primaryFailure = $_
        throw
    }
}
finally {
    try {
        if ($childProcessId -le 0 -and
            -not [string]::IsNullOrWhiteSpace($childPidPath) -and
            (Test-Path -LiteralPath $childPidPath -PathType Leaf)) {
            $candidateChildProcessId = 0
            if ([int]::TryParse(
                    (Get-Content -LiteralPath $childPidPath -Raw -Encoding UTF8).Trim(),
                    [ref]$candidateChildProcessId) -and
                $candidateChildProcessId -gt 0) {
                $childProcessId = $candidateChildProcessId
            }
        }
        if ($parentProcessId -le 0 -and
            -not [string]::IsNullOrWhiteSpace($timeoutReportPath) -and
            (Test-Path -LiteralPath $timeoutReportPath -PathType Leaf)) {
            try {
                $cleanupReportJson =
                    Get-Content -LiteralPath $timeoutReportPath -Raw -Encoding UTF8
                $cleanupReport = ConvertFrom-Stage7Json -Json $cleanupReportJson
                $parentProcessId = [int]$cleanupReport.playerProcessId
            }
            catch {
                $parentProcessId = 0
            }
        }
        if ($futureProcessId -le 0 -and
            -not [string]::IsNullOrWhiteSpace($futureTimeoutReportPath) -and
            (Test-Path -LiteralPath $futureTimeoutReportPath -PathType Leaf)) {
            try {
                $futureCleanupReportJson =
                    Get-Content -LiteralPath $futureTimeoutReportPath -Raw -Encoding UTF8
                $futureCleanupReport = ConvertFrom-Stage7Json -Json $futureCleanupReportJson
                $futureProcessId = [int]$futureCleanupReport.playerProcessId
            }
            catch {
                $futureProcessId = 0
            }
        }

        foreach ($processId in @($childProcessId, $parentProcessId, $futureProcessId)) {
            if ($processId -gt 0) {
                Stop-TestOwnedProcessTree `
                    -ProcessId $processId `
                    -ExpectedExecutablePath $pwshPath `
                    -NotBeforeUtc $testStartedUtc.AddSeconds(-2.0)
            }
        }

        $resolvedTestDirectory = [IO.Path]::GetFullPath($testDirectory)
        $allowedPrefix = [IO.Path]::GetFullPath($allowedRoot).TrimEnd([char[]]@('\', '/')) +
            [IO.Path]::DirectorySeparatorChar
        if (-not $resolvedTestDirectory.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw "拒绝清理阶段7看门狗测试范围外的目录：$resolvedTestDirectory。"
        }
        Assert-NoReparsePointOnExistingPath -Path $resolvedTestDirectory -Boundary $resolvedProject
        $reparseEntries = @(Get-ChildItem -LiteralPath $resolvedTestDirectory -Force -Recurse |
            Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 })
        if ($reparseEntries.Count -gt 0) {
            throw "拒绝清理包含重解析点的阶段7看门狗测试目录：$resolvedTestDirectory。"
        }
        if (Test-Path -LiteralPath $resolvedTestDirectory) {
            Remove-Item -LiteralPath $resolvedTestDirectory -Recurse -Force
        }
    }
    catch {
        if ($null -ne $primaryFailure) {
            Write-Warning "阶段7看门狗自测失败后的清理也失败：$($_.Exception.Message)"
        }
        else {
            throw
        }
    }
}

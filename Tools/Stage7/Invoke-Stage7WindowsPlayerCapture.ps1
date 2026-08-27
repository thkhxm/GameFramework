[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [Parameter(Mandatory = $true)]
    [string]$PlayerPath,

    [string]$UnityCommand = 'unity',

    [Parameter(Mandatory = $true)]
    [string]$BuildProfile,

    [string]$BuildReportPath = '',

    [ValidateRange(0.001, 600000.0)]
    [double]$MaxMainThreadMedianMilliseconds = 16.667,

    [ValidateRange(0.001, 600000.0)]
    [double]$MaxRenderThreadMedianMilliseconds = 16.667,

    [ValidateRange(0.001, 600000.0)]
    [double]$MaxWorkerMedianMilliseconds = 4.0,

    [ValidateRange(0.0, 9223372036854775807.0)]
    [double]$MaxGcAllocBytesPerFrame = 1024.0,

    [ValidateRange(0.0, 9223372036854775807.0)]
    [double]$MaxNativePeakBytes = 1500000000.0,

    [ValidateRange(0.0, 9223372036854775807.0)]
    [double]$MaxNativeAfterShutdownBytes = 1000000000.0,

    [ValidateRange(300, 14400)]
    [int]$TimeoutSeconds = 3600,

    [ValidateRange(30, 1800)]
    [int]$SnapshotTimeoutSeconds = 120,

    [string]$OutputDirectory = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Require-Path {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Description
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Description 不存在：$Path。"
    }

    return (Resolve-Path -LiteralPath $Path).Path
}

function Assert-PlayerLayout {
    param([Parameter(Mandatory = $true)][string]$ExecutablePath)

    if ([IO.Path]::GetExtension($ExecutablePath) -cne '.exe') {
        throw "阶段7 Windows 真实性能采集只接受 .exe Player：$ExecutablePath。"
    }

    $dataDirectory = Join-Path (Split-Path -Parent $ExecutablePath) (([IO.Path]::GetFileNameWithoutExtension($ExecutablePath)) + '_Data')
    if (-not (Test-Path -LiteralPath $dataDirectory -PathType Container)) {
        throw "Player 缺少对应 Data 目录，不能作为已构建的 Windows Player：$dataDirectory。"
    }
}

function Get-RequiredBuildReportProperty {
    param(
        [Parameter(Mandatory = $true)]$Report,
        [Parameter(Mandatory = $true)][string[]]$Names,
        [Parameter(Mandatory = $true)][string]$Description
    )

    foreach ($name in $Names) {
        $property = $Report.PSObject.Properties[$name]
        if ($null -ne $property -and $null -ne $property.Value -and
            -not [string]::IsNullOrWhiteSpace([string]$property.Value)) {
            return $property.Value
        }
    }

    throw "构建报告缺少 $Description，候选字段：$($Names -join '、')。"
}

function Assert-BuildReportIdentity {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$ExpectedProfile,
        [Parameter(Mandatory = $true)][string]$ExpectedPlayer,
        [Parameter(Mandatory = $true)][string]$ExpectedSourceRevision
    )

    $reportPath = Require-Path -Path $Path -Description '阶段7 Windows Player 构建报告'
    try {
        $report = Get-Content -LiteralPath $reportPath -Raw -Encoding UTF8 | ConvertFrom-Json -Depth 16
    }
    catch {
        throw "无法解析阶段7 Windows Player 构建报告：$reportPath；$($_.Exception.Message)"
    }

    $profileId = [string](Get-RequiredBuildReportProperty -Report $report -Names @('profileId') -Description 'profileId')
    if ($profileId -cne $ExpectedProfile) {
        throw "构建报告 profileId 不匹配：期望 $ExpectedProfile，实际 $profileId。"
    }

    $connectWithProfiler = Get-RequiredBuildReportProperty `
        -Report $report `
        -Names @('connectWithProfiler') `
        -Description 'connectWithProfiler'
    if ($connectWithProfiler -isnot [bool] -or -not [bool]$connectWithProfiler) {
        throw '构建报告未证明 BuildOptions.ConnectWithProfiler=true，拒绝将命令行参数视作真实性能证据。'
    }

    $reportedOutput = [string](Get-RequiredBuildReportProperty `
        -Report $report `
        -Names @('actualOutputPath', 'outputPath') `
        -Description '实际 Player 输出路径')
    if (-not [IO.Path]::IsPathRooted($reportedOutput)) {
        throw "构建报告 Player 输出路径必须为绝对路径：$reportedOutput。"
    }
    $resolvedReportedOutput = [IO.Path]::GetFullPath($reportedOutput)
    if (-not [string]::Equals($resolvedReportedOutput, $ExpectedPlayer, [StringComparison]::OrdinalIgnoreCase)) {
        throw "构建报告对应的 Player 不匹配：报告为 $resolvedReportedOutput，采集参数为 $ExpectedPlayer。"
    }

    $reportRevision = [string](Get-RequiredBuildReportProperty `
        -Report $report `
        -Names @('sourceRevision') `
        -Description 'sourceRevision')
    if ($reportRevision -cne $ExpectedSourceRevision) {
        throw "构建报告 sourceRevision 不匹配：期望 $ExpectedSourceRevision，实际 $reportRevision。"
    }

    $buildNumber = [string](Get-RequiredBuildReportProperty `
        -Report $report `
        -Names @('buildNumber') `
        -Description 'buildNumber')
    $buildManifestSha256 = ([string](Get-RequiredBuildReportProperty `
        -Report $report `
        -Names @('buildManifestSha256', 'manifestSha256') `
        -Description 'buildManifestSha256')).ToLowerInvariant()
    if ($buildManifestSha256 -cnotmatch '^[0-9a-f]{64}$') {
        throw "构建报告 buildManifestSha256 必须为 64 位小写十六进制：$buildManifestSha256。"
    }

    return [PSCustomObject]@{
        Path = $reportPath
        BuildNumber = $buildNumber
        BuildManifestSha256 = $buildManifestSha256
    }
}

function Assert-EmbeddedBuildManifestIdentity {
    param(
        [Parameter(Mandatory = $true)][string]$ExpectedPlayer,
        [Parameter(Mandatory = $true)][string]$ExpectedProfile,
        [Parameter(Mandatory = $true)][string]$ExpectedSourceRevision,
        [Parameter(Mandatory = $true)][string]$ExpectedBuildNumber,
        [Parameter(Mandatory = $true)][string]$ExpectedManifestSha256
    )

    $playerDirectory = Split-Path -Parent $ExpectedPlayer
    $playerName = [IO.Path]::GetFileNameWithoutExtension($ExpectedPlayer)
    $manifestPath = Join-Path $playerDirectory "${playerName}_Data\StreamingAssets\tgf\BuildManifest.json"
    $resolvedManifest = Require-Path -Path $manifestPath -Description 'Windows Player 内嵌 BuildManifest'
    try {
        $manifest = Get-Content -LiteralPath $resolvedManifest -Raw -Encoding UTF8 |
            ConvertFrom-Json -Depth 16
    }
    catch {
        throw "无法解析 Windows Player 内嵌 BuildManifest：$resolvedManifest；$($_.Exception.Message)"
    }

    if ([string]$manifest.profileId -cne $ExpectedProfile -or
        [string]$manifest.sourceRevision -cne $ExpectedSourceRevision -or
        [string]$manifest.buildNumber -cne $ExpectedBuildNumber -or
        [string]$manifest.manifestSha256 -cne $ExpectedManifestSha256) {
        throw 'Windows Player 内嵌 BuildManifest 与构建报告或当前源码身份不一致。'
    }
}

function Invoke-PlayerCapture {
    param(
        [Parameter(Mandatory = $true)][string]$ExecutablePath,
        [Parameter(Mandatory = $true)][string[]]$Arguments,
        [Parameter(Mandatory = $true)][string]$StandardOutputPath,
        [Parameter(Mandatory = $true)][string]$StandardErrorPath,
        [Parameter(Mandatory = $true)][string]$SnapshotProgressPath,
        [Parameter(Mandatory = $true)][string]$SnapshotTimeoutReportPath,
        [Parameter(Mandatory = $true)][int]$Timeout,
        [Parameter(Mandatory = $true)][int]$SnapshotTimeout
    )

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
    if (-not $process.Start()) {
        throw 'Windows Player 无法启动。'
    }

    $standardOutput = $process.StandardOutput.ReadToEndAsync()
    $standardError = $process.StandardError.ReadToEndAsync()
    $processStartedUtc = [DateTimeOffset]::UtcNow
    try {
        while (-not $process.WaitForExit(1000)) {
            $now = [DateTimeOffset]::UtcNow
            if (($now - $processStartedUtc).TotalSeconds -gt $Timeout) {
                $process.Kill($true)
                $process.WaitForExit()
                throw "Windows Player 采集超过 $Timeout 秒仍未退出。"
            }

            if (-not (Test-Path -LiteralPath $SnapshotProgressPath -PathType Leaf)) {
                continue
            }

            $progress = $null
            try {
                $progress = Get-Content -LiteralPath $SnapshotProgressPath -Raw -Encoding UTF8 |
                    ConvertFrom-Json
            }
            catch {
                $progress = $null
            }
            if ($null -eq $progress -or
                [string]$progress.schemaVersion -cne '1' -or
                [string]$progress.state -cne 'started') {
                continue
            }

            try {
                $startedUtc = [DateTimeOffset]::ParseExact(
                    [string]$progress.startedUtc,
                    'O',
                    [Globalization.CultureInfo]::InvariantCulture)
            }
            catch {
                continue
            }
            if (($now - $startedUtc).TotalSeconds -le $SnapshotTimeout) {
                continue
            }

            $process.Kill($true)
            $process.WaitForExit()
            [ordered]@{
                schemaVersion = 1
                captureId = [string]$progress.captureId
                sequence = [int]$progress.sequence
                snapshot = [string]$progress.snapshot
                state = 'timed-out'
                timeoutSeconds = $SnapshotTimeout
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
            if (-not $process.HasExited) {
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

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$projectVersionPath = Require-Path -Path (Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt') -Description 'Unity 项目版本文件'
$resolvedPlayer = Require-Path -Path $PlayerPath -Description 'Windows Player'
Assert-PlayerLayout -ExecutablePath $resolvedPlayer

$cliVersion = (& $UnityCommand --version | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or $cliVersion -ne '1.0.0-beta.5') {
    throw "要求 Unity CLI 1.0.0-beta.5，当前结果为：$cliVersion。"
}

$sourceRevision = (& git -C $resolvedProject rev-parse HEAD | Out-String).Trim().ToLowerInvariant()
if ($LASTEXITCODE -ne 0 -or $sourceRevision -cnotmatch '^[0-9a-f]{40,64}$') {
    throw '无法取得当前 Git 修订号，拒绝生成无法追溯的 Player 性能证据。'
}

if ([string]::IsNullOrWhiteSpace($BuildReportPath)) {
    $BuildReportPath = Join-Path $resolvedProject (Join-Path 'Artifacts\BuildReports' "$BuildProfile.json")
}
elseif (-not [IO.Path]::IsPathRooted($BuildReportPath)) {
    $BuildReportPath = Join-Path $resolvedProject $BuildReportPath
}
$buildReportIdentity = Assert-BuildReportIdentity `
    -Path $BuildReportPath `
    -ExpectedProfile $BuildProfile `
    -ExpectedPlayer $resolvedPlayer `
    -ExpectedSourceRevision $sourceRevision
Assert-EmbeddedBuildManifestIdentity `
    -ExpectedPlayer $resolvedPlayer `
    -ExpectedProfile $BuildProfile `
    -ExpectedSourceRevision $sourceRevision `
    -ExpectedBuildNumber $buildReportIdentity.BuildNumber `
    -ExpectedManifestSha256 $buildReportIdentity.BuildManifestSha256

if ([string]::IsNullOrWhiteSpace($OutputDirectory)) {
    $timestamp = [DateTimeOffset]::UtcNow.ToString('yyyyMMddTHHmmssZ', [Globalization.CultureInfo]::InvariantCulture)
    $OutputDirectory = Join-Path $resolvedProject (Join-Path 'Artifacts\Stage7\Windows' $timestamp)
}
elseif (-not [IO.Path]::IsPathRooted($OutputDirectory)) {
    $OutputDirectory = Join-Path $resolvedProject $OutputDirectory
}

$resolvedOutput = [IO.Path]::GetFullPath($OutputDirectory)
$allowedRoot = [IO.Path]::GetFullPath((Join-Path $resolvedProject 'Artifacts\Stage7\Windows'))
$allowedPrefix = $allowedRoot.TrimEnd([char[]]@('\', '/')) + [IO.Path]::DirectorySeparatorChar
if (-not $resolvedOutput.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "Windows Player 性能采集只能写入 $allowedRoot。"
}

if (Test-Path -LiteralPath $resolvedOutput) {
    $existing = Get-ChildItem -LiteralPath $resolvedOutput -Force
    if ($existing.Count -gt 0) {
        throw "目标采集目录必须为空，拒绝混入旧证据：$resolvedOutput。"
    }
}
else {
    New-Item -ItemType Directory -Path $resolvedOutput -Force | Out-Null
}

$playerLog = Join-Path $resolvedOutput 'player.log'
$stdoutLog = Join-Path $resolvedOutput 'player.stdout.log'
$stderrLog = Join-Path $resolvedOutput 'player.stderr.log'
$snapshotProgress = Join-Path $resolvedOutput 'snapshot-progress.json'
$snapshotTimeoutReport = Join-Path $resolvedOutput 'snapshot-timeout.json'
$arguments = @(
    '-logFile', $playerLog,
    '-tgfStage7Capture',
    '-tgfStage7Output', $resolvedOutput,
    '-tgfStage7SourceRevision', $sourceRevision,
    '-tgfStage7BuildProfile', $BuildProfile,
    '-tgfStage7BuildNumber', $buildReportIdentity.BuildNumber,
    '-tgfStage7BuildManifestSha256', $buildReportIdentity.BuildManifestSha256,
    '-tgfStage7AutoconnectProfiler'
)
Invoke-PlayerCapture `
    -ExecutablePath $resolvedPlayer `
    -Arguments $arguments `
    -StandardOutputPath $stdoutLog `
    -StandardErrorPath $stderrLog `
    -SnapshotProgressPath $snapshotProgress `
    -SnapshotTimeoutReportPath $snapshotTimeoutReport `
    -Timeout $TimeoutSeconds `
    -SnapshotTimeout $SnapshotTimeoutSeconds

$requiredFiles = @(
    'player.log',
    'stage7-player.raw',
    'capture-metadata.json',
    'snapshot-progress.json',
    'memory-steady.snap',
    'memory-peak.snap',
    'memory-after-shutdown.snap'
)
foreach ($file in $requiredFiles) {
    $path = Require-Path -Path (Join-Path $resolvedOutput $file) -Description '阶段7 Player 采集文件'
    if ((Get-Item -LiteralPath $path).Length -eq 0) {
        throw "阶段7 Player 采集文件为空：$path。"
    }
}

$finalSnapshotProgress = Get-Content -LiteralPath $snapshotProgress -Raw -Encoding UTF8 |
    ConvertFrom-Json
$captureMetadata = Get-Content `
    -LiteralPath (Join-Path $resolvedOutput 'capture-metadata.json') `
    -Raw `
    -Encoding UTF8 |
    ConvertFrom-Json
$rawProfilerItem = Get-Item -LiteralPath (Join-Path $resolvedOutput 'stage7-player.raw')
$recordedRawProfilerBytes = [long]$captureMetadata.rawProfilerBytes
$recordedRawProfilerSha256 = [string]$captureMetadata.rawProfilerSha256
$actualRawProfilerSha256 =
    (Get-FileHash -LiteralPath $rawProfilerItem.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
if ($recordedRawProfilerBytes -le 0 -or
    $rawProfilerItem.Length -ne $recordedRawProfilerBytes -or
    $recordedRawProfilerSha256 -cnotmatch '^[0-9a-f]{64}$' -or
    $actualRawProfilerSha256 -cne $recordedRawProfilerSha256) {
    throw '阶段7 Player 退出后的 Profiler 原始日志与封口长度或 SHA-256 不一致。'
}
if ([string]$finalSnapshotProgress.schemaVersion -cne '1' -or
    [string]::IsNullOrWhiteSpace([string]$finalSnapshotProgress.captureId) -or
    [string]$finalSnapshotProgress.captureId -cne [string]$captureMetadata.captureId -or
    [int]$finalSnapshotProgress.sequence -ne 3 -or
    [string]$finalSnapshotProgress.snapshot -cne 'memory-after-shutdown.snap' -or
    [string]$finalSnapshotProgress.state -cne 'completed' -or
    [string]::IsNullOrWhiteSpace([string]$finalSnapshotProgress.completedUtc)) {
    throw '阶段7 Player 的最终快照进度不是已完成的 Shutdown 后快照。'
}
$snapshotStartedUtc = [DateTimeOffset]::MinValue
$snapshotCompletedUtc = [DateTimeOffset]::MinValue
if (-not [DateTimeOffset]::TryParse(
        [string]$finalSnapshotProgress.startedUtc,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal,
        [ref]$snapshotStartedUtc) -or
    -not [DateTimeOffset]::TryParse(
        [string]$finalSnapshotProgress.completedUtc,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal,
        [ref]$snapshotCompletedUtc) -or
    $snapshotCompletedUtc -le $snapshotStartedUtc) {
    throw '阶段7 Player 的最终快照进度时间范围无效。'
}

$playerLogText = Get-Content -LiteralPath $playerLog -Raw -Encoding UTF8
if ($playerLogText -match '\[FRAMEWORK_STAGE7_PLAYER_CAPTURE_FAILED\]') {
    throw "Windows Player 报告了阶段7采集失败，请检查：$playerLog。"
}
if ($playerLogText -notmatch '\[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY\]') {
    throw "Windows Player 已退出但缺少阶段7采集成功标记，请检查：$playerLog。"
}

$previousDirectory = $env:TGF_STAGE7_CAPTURE_DIRECTORY
try {
    $env:TGF_STAGE7_CAPTURE_DIRECTORY = $resolvedOutput
    $importLog = Join-Path $resolvedOutput 'import-unity.log'
    & $UnityCommand run $resolvedProject --timeout $TimeoutSeconds --non-interactive --format json -- `
        -disable-assembly-updater `
        -executeMethod TGF.Game.Editor.Stage7.Stage7PlayerEvidenceImporter.ImportForCli `
        -logFile $importLog
    if ($LASTEXITCODE -ne 0) {
        throw "Unity 导入 Windows Player 性能证据失败，退出码：$LASTEXITCODE；日志：$importLog。"
    }
    if ((Get-Content -LiteralPath $importLog -Raw -Encoding UTF8) -notmatch
        '\[FRAMEWORK_STAGE7_PLAYER_EVIDENCE_IMPORTED\]') {
        throw "Unity 导入退出但缺少阶段7导入成功标记，请检查：$importLog。"
    }
}
finally {
    $env:TGF_STAGE7_CAPTURE_DIRECTORY = $previousDirectory
}

$evidenceScript = Join-Path $PSScriptRoot 'New-Stage7PerformanceEvidence.ps1'
& $evidenceScript `
    -ProjectPath $resolvedProject `
    -BenchmarkReportPath (Join-Path $resolvedProject 'Logs\Stage7\benchmark-report.json') `
    -TargetPlatform Windows `
    -MetricsPath (Join-Path $resolvedOutput 'target-metrics.json') `
    -ProfilerDataPath (Join-Path $resolvedOutput 'stage7-player.raw') `
    -ProfileAnalyzerDataPath (Join-Path $resolvedOutput 'stage7-player.pdata') `
    -MemorySnapshotPaths @(
        (Join-Path $resolvedOutput 'memory-steady.snap'),
        (Join-Path $resolvedOutput 'memory-peak.snap'),
        (Join-Path $resolvedOutput 'memory-after-shutdown.snap')) `
    -MinimumSampleFrameCount 300 `
    -MaxJobsMedianMilliseconds 250.0 `
    -MaxJobsToManagedRatio 12.0 `
    -MaxMainThreadMedianMilliseconds $MaxMainThreadMedianMilliseconds `
    -MaxRenderThreadMedianMilliseconds $MaxRenderThreadMedianMilliseconds `
    -MaxWorkerMedianMilliseconds $MaxWorkerMedianMilliseconds `
    -MaxGcAllocBytesPerFrame $MaxGcAllocBytesPerFrame `
    -MaxNativePeakBytes $MaxNativePeakBytes `
    -MaxNativeAfterShutdownBytes $MaxNativeAfterShutdownBytes `
    -OutputPath (Join-Path 'Artifacts\Stage7\Windows' (Join-Path ([IO.Path]::GetFileName($resolvedOutput)) 'performance-evidence.json'))
if ($LASTEXITCODE -ne 0) {
    throw "Windows Player 性能预算或证据验证失败，退出码：$LASTEXITCODE。"
}

Write-Output "[FRAMEWORK_STAGE7_WINDOWS_PLAYER_CAPTURE_READY] directory=$resolvedOutput"

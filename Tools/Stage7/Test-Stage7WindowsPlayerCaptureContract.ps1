[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$files = @(
    'Assets/Game/AOT/Performance/Jobs/Stage7PlayerCaptureController.cs',
    'Assets/Game/AOT/Performance/Jobs/Stage7ProfilerCaptureProtocol.cs',
    'Assets/Game/Editor/Stage7/Stage7PlayerEvidenceImporter.cs',
    'Tools/Stage7/Invoke-Stage7WindowsPlayerCapture.ps1',
    'Assets/Game/Editor/Stage7/Stage7BenchmarkRunner.cs',
    'Tools/Stage7/Invoke-Stage7EditorBenchmark.ps1',
    'Tools/Stage7/New-Stage7PerformanceEvidence.ps1',
    'Tools/Stage7/Stage7WindowsPlayerCaptureProcess.ps1',
    'Tools/Stage7/Test-Stage7WindowsPlayerCaptureWatchdog.ps1',
    'Tools/Stage7/Stage7Json.ps1',
    'Tools/Stage7/Test-Stage7CaptureCooldownEvidence.ps1',
    'Tools/Stage7/Invoke-Stage7SnapshotDiagnosticMatrix.ps1',
    'Tools/Stage7/Stage7ResourceState.ps1'
)
foreach ($relativePath in $files) {
    $path = Join-Path $resolvedProject $relativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "阶段7 Windows Player 采集契约缺少文件：$relativePath。"
    }
}

$runtimeSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[0]) -Raw -Encoding UTF8
$protocolSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[1]) -Raw -Encoding UTF8
$editorSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[2]) -Raw -Encoding UTF8
$orchestrator = Get-Content -LiteralPath (Join-Path $resolvedProject $files[3]) -Raw -Encoding UTF8
$benchmarkSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[4]) -Raw -Encoding UTF8
$benchmarkOrchestrator = Get-Content -LiteralPath (Join-Path $resolvedProject $files[5]) -Raw -Encoding UTF8
$evidenceSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[6]) -Raw -Encoding UTF8
$processSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[7]) -Raw -Encoding UTF8
$watchdogTestSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[8]) -Raw -Encoding UTF8
$jsonSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[9]) -Raw -Encoding UTF8
$diagnosticSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[11]) -Raw -Encoding UTF8
$resourceStateSource = Get-Content -LiteralPath (Join-Path $resolvedProject $files[12]) -Raw -Encoding UTF8

function Get-CSharpMethodBody {
    param(
        [Parameter(Mandatory = $true)][string]$Source,
        [Parameter(Mandatory = $true)][string]$DeclarationPattern,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $declaration = [Regex]::Match(
        $Source,
        $DeclarationPattern,
        [Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $declaration.Success) {
        throw "阶段7静态契约找不到方法：$Description。"
    }

    $openingBrace = $Source.IndexOf('{', $declaration.Index + $declaration.Length)
    if ($openingBrace -lt 0) {
        throw "阶段7静态契约找不到方法体起点：$Description。"
    }

    $depth = 0
    for ($index = $openingBrace; $index -lt $Source.Length; $index++) {
        $character = $Source[$index]
        if ($character -eq '{') {
            $depth++
        }
        elseif ($character -eq '}') {
            $depth--
            if ($depth -eq 0) {
                return $Source.Substring($openingBrace + 1, $index - $openingBrace - 1)
            }
        }
    }

    throw "阶段7静态契约找不到方法体终点：$Description。"
}

function Assert-NoDirectGitStatusCommand {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $tokens = $null
    $parseErrors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile(
        $Path,
        [ref]$tokens,
        [ref]$parseErrors)
    if (@($parseErrors).Count -ne 0) {
        throw "$Description 语法解析失败：$(@($parseErrors.Message) -join '；')。"
    }
    $directStatusCommands = @($ast.FindAll({
                param($node)
                if ($node -isnot [System.Management.Automation.Language.CommandAst] -or
                    $node.GetCommandName() -cne 'git') {
                    return $false
                }
                return @($node.CommandElements | ForEach-Object {
                        $_.Extent.Text
                    }) -contains 'status'
            }, $true))
    if ($directStatusCommands.Count -ne 0) {
        throw "$Description 仍包含通用直接 Git status 调用。"
    }
}

$runtimeTokens = @(
    'Profiler.logFile',
    'Profiler.enableBinaryLog = true',
    'Profiler.EmitSessionMetaData',
    'Profiler.EmitFrameMetaData',
    'PlayerConnection.instance.isConnected',
    'BuildNumberSwitch',
    'BuildManifestSha256Switch',
    'MemoryProfiler.TakeSnapshot',
    'SnapshotCaptureFlags',
    'CaptureMetadataSchemaVersion = "4"',
    'SnapshotProgressSchemaVersion = "4"',
    'DiagnosticModeSwitch',
    'DiagnosticModeReadyLogMarker',
    'DiagnosticReadyLogMarker',
    'ProductionCaptureMode',
    'ProductionBaselineDiagnosticMode',
    'ThreeWithoutShutdownCaptureMode',
    'SingleAfterShutdownCaptureMode',
    'captureMode = captureMode',
    'AfterPeakSettleFrames',
    'AfterShutdownSettleFrames',
    'AfterShutdownSettleSeconds',
    'Time.realtimeSinceStartupAsDouble',
    'actualAfterShutdownSettleFrames',
    'actualAfterShutdownSettleSeconds',
    'shutdownInvocationCount',
    'persistentContainersBeforeShutdown',
    'persistentContainersAfterShutdown',
    'serviceDisposeCompletedUtc',
    'acceptedSnapshotCallbackCount',
    'completedSnapshotFinalizationCount',
    'minimumSnapshotFinalizationPlayerLoopDelay',
    'lastSnapshotCallbackPlayerLoopSequence',
    'lastSnapshotFinalizationPlayerLoopSequence',
    'lastSnapshotCallbackReceivedUtc',
    'callbackReceivedUtc',
    'callbackPlayerLoopSequence',
    'finalizationPlayerLoopSequence',
    'deferredPlayerLoopCount',
    'diagnosticNoShutdownAnchorUnityFrame',
    'SnapshotProgressFileName',
    'GetExpectedSnapshotSequence',
    'CapturePhase.SteadySnapshot => 1',
    'CapturePhase.PeakSnapshot => 2',
    'CapturePhase.AfterShutdownSnapshot => 3',
    'captureId = metadata.captureId',
    'sequence = sequence',
    'StartingProfiler',
    'StoppingProfiler',
    'WaitingForRawProfilerFlush',
    'ReadyForPeakSnapshot',
    'RequiredRawProfilerStableDuration',
    'ComputeSha256(metadata.rawProfilerPath)',
    'rawProfilerSha256',
    'Profiler.enabled ||',
    'Profiler.logFile = string.Empty',
    'File.Replace(temporaryPath, path, null)',
    'memory-steady.snap',
    'memory-peak.snap',
    'memory-after-shutdown.snap',
    'JobsBurstPerformanceService',
    'FrameworkApplicationLifetime.RequestQuit(0)',
    'FrameworkApplicationLifetime.RequestQuit(2)'
)
foreach ($token in $runtimeTokens) {
    if (-not $runtimeSource.Contains($token)) {
        throw "阶段7 Player 运行时采集缺少真实性能证据：$token。"
    }
}

$snapshotCallbackBody = Get-CSharpMethodBody `
    -Source $runtimeSource `
    -DeclarationPattern 'private\s+void\s+OnSnapshotCompleted\s*\(' `
    -Description 'OnSnapshotCompleted'
if ($snapshotCallbackBody -notmatch '\bsnapshotCompletionLatch\s*\.\s*RecordCallback\s*\(') {
    throw '阶段7 Memory Profiler 回调必须只把结果登记到线程安全 latch。'
}
$forbiddenCallbackPatterns = [ordered]@{
    '\b(?:File|Directory)\s*\.' = '文件系统访问'
    '\bWriteSnapshotProgress\s*\(' = '快照进度写入'
    '\bWriteMetadata\s*\(' = '采集元数据写入'
    '\bCompleteCapture\s*\(' = '采集完成与退出'
    '\bFail\s*\(' = '失败与退出'
    '\bFrameworkApplicationLifetime\s*\.' = '应用生命周期操作'
    '\bDebug\s*\.' = 'Unity 日志操作'
    '\bphase\s*=(?!=)' = '采集阶段赋值'
}
foreach ($entry in $forbiddenCallbackPatterns.GetEnumerator()) {
    if ($snapshotCallbackBody -match $entry.Key) {
        throw "阶段7 OnSnapshotCompleted 纯回调体不得执行$($entry.Value)。"
    }
}

$updateBody = Get-CSharpMethodBody `
    -Source $runtimeSource `
    -DeclarationPattern 'private\s+void\s+Update\s*\(' `
    -Description 'Update'
$callbackConsumption = [Regex]::Match(
    $updateBody,
    '\bsnapshotCompletionLatch\s*\.\s*TryTake\s*\(')
$snapshotTimeout = [Regex]::Match(
    $updateBody,
    '\bsnapshotWaitFrames\s*>\s*SnapshotTimeoutFrames')
if (-not $callbackConsumption.Success -or
    -not $snapshotTimeout.Success -or
    $callbackConsumption.Index -ge $snapshotTimeout.Index) {
    throw '阶段7 Update 必须先消费快照回调 latch，再执行快照超时判定。'
}

$snapshotFinalizerBody = Get-CSharpMethodBody `
    -Source $runtimeSource `
    -DeclarationPattern 'private\s+void\s+FinalizeSnapshotCompletion\s*\(' `
    -Description 'FinalizeSnapshotCompletion'
foreach ($entry in ([ordered]@{
            '\bFile\s*\.\s*Move\s*\(' = 'File.Move'
            '\bWriteSnapshotProgress\s*\(' = 'WriteSnapshotProgress'
            '\bphase\s*=(?!=)' = '采集阶段推进'
        }).GetEnumerator()) {
    if ($snapshotFinalizerBody -notmatch $entry.Key) {
        throw "阶段7快照主线程 finalizer 缺少$($entry.Value)。"
    }
}

if ($runtimeSource.Contains('buildNumber = Application.version')) {
    throw '阶段7 Player 不得将 Application.version 冒充构建报告中的 buildNumber。'
}

if ($runtimeSource.Contains('CaptureFlags.NativeAllocationSites')) {
    throw '阶段7 Player 不得请求普通 Unity Player 无法提供的 NativeAllocationSites。'
}

if ($runtimeSource -match 'private\s+const\s+int\s+WarmupFrames\s*=\s*30\s*;') {
    throw '阶段7 Player 预热不得退回 30 帧，启动期噪声不能混入稳态采样。'
}

foreach ($token in @('SessionTag', 'FrameTag', 'Stage7ProfilerFrameMetadata', 'Stage7ProfilerSessionMetadata')) {
    if (-not $protocolSource.Contains($token)) {
        throw "阶段7 Player 原始 Profiler 协议缺少帧身份契约：$token。"
    }
}

$editorTokens = @(
    'Unity.Performance.Profile-Analyzer.Editor',
    'Unity.MemoryProfiler.Editor',
    'ProfilerDriver',
    'RawFrameDataView',
    'GetFrameMetaData',
    'PullFromProfiler',
    'ProfileData',
    'CachedSnapshot',
    'AllMemorySummaryModelBuilder',
    'throw new InvalidOperationException',
    'stage7-player.pdata',
    'target-metrics.json',
    'ValidateSnapshotProgress',
    'configuredAfterShutdownSettleSeconds',
    'afterShutdownSnapshotRequestedRealtimeSeconds',
    'acceptedSnapshotCallbackCount',
    'completedSnapshotFinalizationCount',
    'minimumSnapshotFinalizationPlayerLoopDelay',
    'callbackPlayerLoopSequence',
    'finalizationPlayerLoopSequence',
    'deferredPlayerLoopCount',
    '阶段七 Player 的峰值回调退场或关闭后单调时钟冷却证据不足'
)
foreach ($token in $editorTokens) {
    if (-not $editorSource.Contains($token)) {
        throw "阶段7 Player 编辑器导入缺少严格接口契约：$token。"
    }
}

$scriptTokens = @(
    'TGF.Game.Editor.Stage7.Stage7PlayerEvidenceImporter.ImportForCli',
    'New-Stage7PerformanceEvidence.ps1',
    'memory-steady.snap',
    'memory-peak.snap',
    'memory-after-shutdown.snap',
    'MaxMainThreadMedianMilliseconds',
    'MaxNativeAfterShutdownBytes',
    'BuildReportPath',
    'connectWithProfiler',
    'sourceRevision',
    'buildNumber',
    'buildManifestSha256',
    'StreamingAssets\tgf\BuildManifest.json',
    'Assert-EmbeddedBuildManifestIdentity',
    'SnapshotTimeoutSeconds',
    "'-stage3StateRoot'",
    "'resource-state'",
    'New-Stage7HistoricalResourceLedgerFixture',
    'Assert-Stage7OfflineResourceLedgerCanonical',
    'snapshot-progress.json',
    'snapshot-timeout.json',
    'finalSnapshotProgress.captureId',
    'finalSnapshotProgress.sequence -ne 3',
    'recordedRawProfilerSha256',
    'Assert-Stage7SnapshotFinalizationEvidence',
    'Stage7WindowsPlayerCaptureProcess.ps1',
    'ConvertFrom-Stage7Json',
    'Assert-Stage7CaptureCooldownEvidence',
    "captureMode -cne 'production'",
    'shutdownInvocationCount -ne 1',
    'persistentContainersAfterShutdown -ne 0'
)
foreach ($token in $scriptTokens) {
    if (-not $orchestrator.Contains($token)) {
        throw "阶段7 Windows 编排缺少验收契约：$token。"
    }
}

$processTokens = @(
    'ConvertFrom-Stage7Json',
    'ConvertTo-Stage7DateTimeOffset',
    'Read-Stage7SnapshotProgressForWatchdog',
    '[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete',
    'ExpectedSnapshotNames',
    'ExpectedCaptureMode',
    'progress.captureMode -cne $ExpectedCaptureMode',
    '$process.Kill($true)',
    '$processStarted',
    'if ($processStarted -and -not $process.HasExited)',
    '$processStopwatch = [Diagnostics.Stopwatch]::StartNew()',
    '$snapshotStopwatch = [Diagnostics.Stopwatch]::StartNew()',
    'initialUtcAgeSeconds',
    'monotonicObservedSeconds',
    'SnapshotTimeoutReportPath',
    "progress.schemaVersion -cne '4'"
)
foreach ($token in $processTokens) {
    if (-not $processSource.Contains($token)) {
        throw "阶段7 Windows 进程看门狗缺少验收契约：$token。"
    }
}

if ($processSource.Contains('Get-Content -LiteralPath $SnapshotProgressPath')) {
    throw '阶段7 Windows 进程看门狗读取快照进度时不得阻止原子替换删除旧文件。'
}

foreach ($token in @(
    '-SnapshotTimeout 1',
    "snapshot = 'memory-after-shutdown.snap'",
    'ConvertFrom-Stage7Json',
    'legacyParsedTimestamp',
    '$legacyParsedTimestamp -isnot [DateTime]',
    'legacyNormalizedTimestamp.ToUniversalTime()',
    'Start-Process -FilePath',
    '$childProcessId',
    "startedUtc = [DateTimeOffset]::UtcNow.AddHours(1.0).ToString('O')",
    'futureReport.monotonicObservedSeconds',
    'partialSnapshotExists',
    'partialSnapshotSha256',
    'partialSnapshotFooterHex',
    '[IO.File]::Replace',
    '[IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete',
    'Wait-TestProcessExit',
    'Stop-TestOwnedProcessTree',
    'ReparsePoint',
    "Join-Path `$PSHOME 'pwsh.exe'",
    '[FRAMEWORK_STAGE7_WATCHDOG_SELF_TEST_READY]')) {
    if (-not $watchdogTestSource.Contains($token)) {
        throw "阶段7 Windows 看门狗动态测试缺少验收契约：$token。"
    }
}

if ($processSource.Contains('($now - $processStartedUtc).TotalSeconds') -or
    $processSource.Contains('($now - $startedUtc).TotalSeconds -le $SnapshotTimeout')) {
    throw '阶段7 Windows 看门狗不得把可回拨的墙上时钟作为最终硬超时依据。'
}

foreach ($token in @(
    "Parameters.ContainsKey('DateKind')",
    "parameters.DateKind = 'String'",
    '$Value -is [DateTime]',
    '[DateTimeOffset]::ParseExact',
    'Assert-Stage7SnapshotFinalizationEvidence',
    'Assert-Stage7CaptureCooldownEvidence',
    "expectedShutdownFrames = 120",
    "expectedShutdownSeconds = 2.0",
    "metadataSchema -cne '4'",
    "captureMode -cne 'production'",
    'serviceDisposeCompletedUtc',
    'acceptedSnapshotCallbackCount',
    'completedSnapshotFinalizationCount',
    'minimumSnapshotFinalizationPlayerLoopDelay',
    'lastSnapshotCallbackPlayerLoopSequence',
    'lastSnapshotFinalizationPlayerLoopSequence',
    'lastSnapshotCallbackReceivedUtc',
    'callbackReceivedUtc',
    'callbackPlayerLoopSequence',
    'finalizationPlayerLoopSequence',
    'deferredPlayerLoopCount')) {
    if (-not $jsonSource.Contains($token)) {
        throw "阶段7 JSON 时间兼容层缺少验收契约：$token。"
    }
}

if ($orchestrator.Contains("'-nographics'")) {
    throw '阶段7 Windows Player 采集不得使用 -nographics，否则无法采集真实 Render Thread。'
}

$benchmarkTokens = @(
    'SourceRevisionEnvironmentVariable = "TGF_SOURCE_REVISION"',
    'schemaVersion = "2"',
    'rev-parse',
    'status',
    '--untracked-files=all',
    'WorkingDirectory = root'
)
foreach ($token in $benchmarkTokens) {
    if (-not $benchmarkSource.Contains($token)) {
        throw "阶段7 Editor 基准缺少源码身份契约：$token。"
    }
}

foreach ($token in @(
    'git -C $resolvedProject rev-parse --verify HEAD',
    'FrameworkPathContracts.ps1',
    'Get-FrameworkFrozenGitStatusExcludedRelativePaths',
    'Get-FrameworkGitStatus',
    '-UntrackedFiles all',
    '-ExcludedRelativePaths $frozenGitStatusExcludedRelativePaths',
    '$env:TGF_SOURCE_REVISION = $sourceRevision',
    '$env:TGF_SOURCE_REVISION = $previousSourceRevision')) {
    if (-not $benchmarkOrchestrator.Contains($token)) {
        throw "阶段7 Editor 基准编排缺少干净 HEAD 绑定：$token。"
    }
}

foreach ($token in @(
    "schemaVersion 必须为 2",
    'benchmarkSourceRevision',
    'rev-parse --verify HEAD',
    '$sourceRevision -cne $benchmarkSourceRevision',
    'budgetChecks',
    'passed = $allPassed',
    '$MemorySnapshotPaths.Count -ne 3',
    'expectedWindowsSnapshotNames',
    'uniqueWindowsSnapshotPaths',
    'uniqueWindowsSnapshotHashes',
    'windowsCaptureDirectory',
    'capture-metadata.json',
    'actualRawProfilerSha256',
    'snapshot-progress.json',
    'snapshot-timeout.json',
    "Filter '*.tmpsnap'",
    'snapshotProgress.sequence -ne 3',
    "captureMetadata.schemaVersion -cne '4'",
    "captureMetadata.captureMode -cne 'production'",
    'captureMetadata.shutdownInvocationCount -ne 1',
    'captureMetadata.persistentContainersAfterShutdown -ne 0',
    'Assert-Stage7SnapshotFinalizationEvidence',
    "-CaptureMode 'production'")) {
    if (-not $evidenceSource.Contains($token)) {
        throw "阶段7证据生成缺少修订号或预算闭环：$token。"
    }
}

foreach ($token in @(
    "`$modeOrder = @('production-baseline', 'three-no-shutdown', 'single-after-shutdown')",
    'modeIndex = (($attempt - 1) + $modeOffset) % $modeOrder.Count',
    "expectedSequence = if (`$mode -ceq 'single-after-shutdown') { 1 } else { 3 }",
    '-tgfStage7DiagnosticMode',
    "'-stage3StateRoot'",
    "'resource-state'",
    'New-Stage7HistoricalResourceLedgerFixture',
    'Assert-Stage7OfflineResourceLedgerCanonical',
    '\[FRAMEWORK_STAGE7_DIAGNOSTIC_CAPTURE_READY\]',
    '\[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY\]',
    "metadata.schemaVersion -cne '4'",
    'metadata.captureMode -cne $Mode',
    'progress.captureMode -cne $Mode',
    'timeout.captureMode -cne $Mode',
    '\[FRAMEWORK_STAGE7_DIAGNOSTIC_MODE_READY\]',
    'FrameworkPathContracts.ps1',
    'Get-FrameworkFrozenGitStatusExcludedRelativePaths',
    'Get-FrameworkGitStatus',
    '-UntrackedFiles all',
    '-ExcludedRelativePaths $frozenGitStatusExcludedRelativePaths',
    'controllerSha256',
    'playerSha256',
    'gameAssemblySha256',
    'unityPlayerSha256',
    'globalMetadataSha256',
    'embeddedManifestFileSha256',
    'buildReportSha256',
    "@('buildManifestSha256', 'manifestSha256')",
    "[string]`$buildReport.result -cne 'Succeeded'",
    "[string]`$buildReport.actualPlatform -cne 'StandaloneWindows64'",
    "@('Development', 'Il2CPP', 'ConnectWithProfiler')",
    '[ValidateRange(3, 5)]',
    '[AllowEmptyString()][string]$FailureMessage',
    '[Parameter(Mandatory = $true)][bool]$EvidenceValid',
    '-ExpectedCaptureMode $mode',
    '-EvidenceValid $ledgerCanonical',
    'Assert-Stage7SnapshotFinalizationEvidence',
    '-CaptureMode $Mode',
    'evidenceValid = $EvidenceValid',
    'ledgerCanonical = $EvidenceValid',
    'invalidEvidenceCount',
    "'invalid'",
    'attemptsPerMode = $AttemptsPerMode',
    "'inconsistent'",
    "'inconclusive'",
    'same-process-third-snapshot-stall',
    'shutdown-state-snapshot-stall',
    'combined-or-shared-snapshot-stall',
    'third-snapshot-shutdown-interaction-stall',
    'baseline-not-reproduced',
    '[FRAMEWORK_STAGE7_DIAGNOSTIC_MATRIX_READY]')) {
    if (-not $diagnosticSource.Contains($token)) {
        throw "阶段7诊断矩阵缺少隔离、来源或分类契约：$token。"
    }
}

Assert-NoDirectGitStatusCommand `
    -Path (Join-Path $resolvedProject $files[5]) `
    -Description '阶段7 Editor 基准编排'
Assert-NoDirectGitStatusCommand `
    -Path (Join-Path $resolvedProject $files[11]) `
    -Description '阶段7诊断矩阵'

$inconclusiveGuardIndex = $diagnosticSource.IndexOf(
    "if (`$classification -ceq 'inconclusive')",
    [StringComparison]::Ordinal)
$readyMarkerIndex = $diagnosticSource.IndexOf(
    '[FRAMEWORK_STAGE7_DIAGNOSTIC_MATRIX_READY]',
    [StringComparison]::Ordinal)
if ($inconclusiveGuardIndex -lt 0 -or
    $readyMarkerIndex -le $inconclusiveGuardIndex) {
    throw '阶段7诊断矩阵必须先拒绝无效或不一致证据，再输出就绪标记。'
}

foreach ($token in @(
    'stage7-historical-current-',
    'stage7-historical-previous-',
    'previousStableVersion',
    'ExpectedBuiltInVersion',
    'Compare-Object',
    'UTF8Encoding')) {
    if (-not $resourceStateSource.Contains($token)) {
        throw "阶段7 Offline 历史账本回归夹具缺少契约：$token。"
    }
}

Write-Output '[FRAMEWORK_STAGE7_WINDOWS_CAPTURE_CONTRACT_READY] Windows Player 真实性能采集契约通过。'

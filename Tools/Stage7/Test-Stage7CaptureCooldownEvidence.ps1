[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot 'Stage7Json.ps1')

function Copy-Stage7JsonObject {
    param([Parameter(Mandatory = $true)]$Value)

    return ConvertFrom-Stage7Json -Json ($Value | ConvertTo-Json -Depth 8)
}

function Assert-Stage7Failure {
    param(
        [Parameter(Mandatory = $true)][scriptblock]$Action,
        [Parameter(Mandatory = $true)][string]$ExpectedMessage
    )

    $caught = $null
    try {
        & $Action
    }
    catch {
        $caught = $_
    }

    if ($null -eq $caught -or $caught.Exception.Message -notmatch $ExpectedMessage) {
        throw "阶段7冷却证据负例未按预期失败：$ExpectedMessage。"
    }
}

$captureId = [Convert]::ToBase64String([Guid]::NewGuid().ToByteArray())
$captureStartedUtc = [DateTimeOffset]::ParseExact(
    '2026-08-27T15:00:00.0000000+00:00',
    'O',
    [Globalization.CultureInfo]::InvariantCulture)
$peakUtc = $captureStartedUtc.AddMinutes(1.0)
$shutdownUtc = $peakUtc.AddMilliseconds(50.0)
$requestedUtc = $shutdownUtc.AddSeconds(2.1)
$completedUtc = $requestedUtc.AddSeconds(1.0)
$callbackUtc = $requestedUtc.AddMilliseconds(750.0)
$captureEndedUtc = $completedUtc.AddMilliseconds(10.0)
$metadata = [pscustomobject][ordered]@{
    schemaVersion = '4'
    captureMode = 'production'
    captureId = $captureId
    configuredAfterPeakSettleFrames = 1
    configuredAfterShutdownSettleFrames = 120
    configuredAfterShutdownSettleSeconds = 2.0
    captureStartedUtc = $captureStartedUtc.ToString('O')
    peakSnapshotCompletedUtc = $peakUtc.ToString('O')
    peakSnapshotCompletedUnityFrame = 1000
    peakSnapshotCompletedRealtimeSeconds = 60.0
    shutdownCompletedUtc = $shutdownUtc.ToString('O')
    shutdownCompletedUnityFrame = 1002
    shutdownCompletedRealtimeSeconds = 60.05
    afterShutdownSnapshotRequestedUtc = $requestedUtc.ToString('O')
    afterShutdownSnapshotRequestedUnityFrame = 1122
    afterShutdownSnapshotRequestedRealtimeSeconds = 62.15
    actualAfterShutdownSettleFrames = 120
    actualAfterShutdownSettleSeconds = 2.1
    shutdownInvocationCount = 1
    persistentContainersBeforeShutdown = 3
    persistentContainersAfterShutdown = 0
    serviceDisposeCompletedUtc = $shutdownUtc.AddMilliseconds(-1.0).ToString('O')
    acceptedSnapshotCallbackCount = 3
    completedSnapshotFinalizationCount = 3
    minimumSnapshotFinalizationPlayerLoopDelay = 1
    lastSnapshotCallbackPlayerLoopSequence = 3003
    lastSnapshotFinalizationPlayerLoopSequence = 3004
    lastSnapshotCallbackReceivedUtc = $callbackUtc.ToString('O')
    captureEndedUtc = $captureEndedUtc.ToString('O')
}
$progress = [pscustomobject][ordered]@{
    schemaVersion = '4'
    captureId = $captureId
    captureMode = 'production'
    sequence = 3
    snapshot = 'memory-after-shutdown.snap'
    state = 'completed'
    startedUtc = $requestedUtc.ToString('O')
    completedUtc = $completedUtc.ToString('O')
    callbackReceivedUtc = $callbackUtc.ToString('O')
    callbackPlayerLoopSequence = 3003
    finalizationPlayerLoopSequence = 3004
    deferredPlayerLoopCount = 1
    configuredAfterPeakSettleFrames = 1
    configuredAfterShutdownSettleFrames = 120
    configuredAfterShutdownSettleSeconds = 2.0
    peakSnapshotCompletedUtc = $peakUtc.ToString('O')
    peakSnapshotCompletedUnityFrame = 1000
    peakSnapshotCompletedRealtimeSeconds = 60.0
    shutdownCompletedUtc = $shutdownUtc.ToString('O')
    shutdownCompletedUnityFrame = 1002
    shutdownCompletedRealtimeSeconds = 60.05
    afterShutdownSnapshotRequestedUtc = $requestedUtc.ToString('O')
    afterShutdownSnapshotRequestedUnityFrame = 1122
    afterShutdownSnapshotRequestedRealtimeSeconds = 62.15
    actualAfterShutdownSettleFrames = 120
    actualAfterShutdownSettleSeconds = 2.1
    shutdownInvocationCount = 1
    persistentContainersBeforeShutdown = 3
    persistentContainersAfterShutdown = 0
    serviceDisposeCompletedUtc = $metadata.serviceDisposeCompletedUtc
}

$result = Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $progress
if ([int]$result.afterShutdownSettleFrames -ne 120 -or
    [Math]::Abs([double]$result.afterShutdownSettleSeconds - 2.1) -gt 0.000001 -or
    [long]$result.finalDeferredPlayerLoopCount -ne 1L) {
    throw '阶段7冷却证据正例没有返回已复算的沉降量。'
}

$singleMetadata = Copy-Stage7JsonObject -Value $metadata
$singleProgress = Copy-Stage7JsonObject -Value $progress
$singleMetadata.captureMode = 'single-after-shutdown'
$singleMetadata.acceptedSnapshotCallbackCount = 1
$singleMetadata.completedSnapshotFinalizationCount = 1
$singleProgress.captureMode = 'single-after-shutdown'
$singleProgress.sequence = 1
$singleResult = Assert-Stage7SnapshotFinalizationEvidence `
    -Metadata $singleMetadata `
    -Progress $singleProgress `
    -CaptureMode 'single-after-shutdown'
if ([int]$singleResult.expectedSnapshotCount -ne 1) {
    throw '阶段7单快照诊断模式没有锁定到一次回调与一次主线程收尾。'
}

foreach ($threeSnapshotMode in @('production-baseline', 'three-no-shutdown')) {
    $diagnosticModeMetadata = Copy-Stage7JsonObject -Value $metadata
    $diagnosticModeProgress = Copy-Stage7JsonObject -Value $progress
    $diagnosticModeMetadata.captureMode = $threeSnapshotMode
    $diagnosticModeProgress.captureMode = $threeSnapshotMode
    $diagnosticModeResult = Assert-Stage7SnapshotFinalizationEvidence `
        -Metadata $diagnosticModeMetadata `
        -Progress $diagnosticModeProgress `
        -CaptureMode $threeSnapshotMode
    if ([int]$diagnosticModeResult.expectedSnapshotCount -ne 3) {
        throw "阶段7诊断模式 $threeSnapshotMode 没有锁定到三次回调与三次主线程收尾。"
    }
}

$wrongCountMetadata = Copy-Stage7JsonObject -Value $metadata
$wrongCountMetadata.acceptedSnapshotCallbackCount = 2
Assert-Stage7Failure -ExpectedMessage '按模式完整接收' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $wrongCountMetadata -Progress $progress
}

$zeroMinimumMetadata = Copy-Stage7JsonObject -Value $metadata
$zeroMinimumMetadata.minimumSnapshotFinalizationPlayerLoopDelay = 0
Assert-Stage7Failure -ExpectedMessage '至少延后一轮 PlayerLoop' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $zeroMinimumMetadata -Progress $progress
}

$minimumExceedsFinalMetadata = Copy-Stage7JsonObject -Value $metadata
$minimumExceedsFinalMetadata.minimumSnapshotFinalizationPlayerLoopDelay = 2
Assert-Stage7Failure -ExpectedMessage '至少延后一轮 PlayerLoop' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $minimumExceedsFinalMetadata -Progress $progress
}

$sameLoopMetadata = Copy-Stage7JsonObject -Value $metadata
$sameLoopProgress = Copy-Stage7JsonObject -Value $progress
$sameLoopMetadata.lastSnapshotFinalizationPlayerLoopSequence = 3003
$sameLoopProgress.finalizationPlayerLoopSequence = 3003
$sameLoopProgress.deferredPlayerLoopCount = 0
Assert-Stage7Failure -ExpectedMessage '至少延后一轮 PlayerLoop' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $sameLoopMetadata -Progress $sameLoopProgress
}

$wrongDeferredProgress = Copy-Stage7JsonObject -Value $progress
$wrongDeferredProgress.deferredPlayerLoopCount = 2
Assert-Stage7Failure -ExpectedMessage '至少延后一轮 PlayerLoop' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $wrongDeferredProgress
}

$mismatchedCallbackUtcProgress = Copy-Stage7JsonObject -Value $progress
$mismatchedCallbackUtcProgress.callbackReceivedUtc = $callbackUtc.AddMilliseconds(1.0).ToString('O')
Assert-Stage7Failure -ExpectedMessage '回调 UTC.*不一致' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $mismatchedCallbackUtcProgress
}

$earlyCallbackMetadata = Copy-Stage7JsonObject -Value $metadata
$earlyCallbackProgress = Copy-Stage7JsonObject -Value $progress
$earlyCallbackMetadata.lastSnapshotCallbackReceivedUtc = $requestedUtc.ToString('O')
$earlyCallbackProgress.callbackReceivedUtc = $requestedUtc.ToString('O')
Assert-Stage7Failure -ExpectedMessage '请求、回调与主线程收尾.*顺序无效' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $earlyCallbackMetadata -Progress $earlyCallbackProgress
}

$earlyFinalizationProgress = Copy-Stage7JsonObject -Value $progress
$earlyFinalizationProgress.completedUtc = $callbackUtc.ToString('O')
Assert-Stage7Failure -ExpectedMessage '请求、回调与主线程收尾.*顺序无效' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $earlyFinalizationProgress
}

$shortMetadata = Copy-Stage7JsonObject -Value $metadata
$shortProgress = Copy-Stage7JsonObject -Value $progress
$shortMetadata.afterShutdownSnapshotRequestedUnityFrame = 1121
$shortMetadata.actualAfterShutdownSettleFrames = 119
$shortProgress.afterShutdownSnapshotRequestedUnityFrame = 1121
$shortProgress.actualAfterShutdownSettleFrames = 119
Assert-Stage7Failure -ExpectedMessage '冷却证据不足' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $shortMetadata -Progress $shortProgress
}

$mismatchedProgress = Copy-Stage7JsonObject -Value $progress
$mismatchedProgress.actualAfterShutdownSettleSeconds = 2.2
Assert-Stage7Failure -ExpectedMessage '两份证据不一致' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $mismatchedProgress
}

$nanProgress = Copy-Stage7JsonObject -Value $progress
$nanProgress.actualAfterShutdownSettleSeconds = [double]::NaN
Assert-Stage7Failure -ExpectedMessage '两份证据不一致' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $nanProgress
}

$infiniteProgress = Copy-Stage7JsonObject -Value $progress
$infiniteProgress.configuredAfterShutdownSettleSeconds = [double]::PositiveInfinity
Assert-Stage7Failure -ExpectedMessage '两份证据不一致' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $infiniteProgress
}

$lateCompletionProgress = Copy-Stage7JsonObject -Value $progress
$lateCompletionProgress.completedUtc = $captureEndedUtc.AddSeconds(1.0).ToString('O')
Assert-Stage7Failure -ExpectedMessage 'UTC 审计顺序无效' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $metadata -Progress $lateCompletionProgress
}

$diagnosticMetadata = Copy-Stage7JsonObject -Value $metadata
$diagnosticMetadata.captureMode = 'three-no-shutdown'
Assert-Stage7Failure -ExpectedMessage '最终状态无效' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $diagnosticMetadata -Progress $progress
}

$leakedMetadata = Copy-Stage7JsonObject -Value $metadata
$leakedMetadata.persistentContainersAfterShutdown = 1
Assert-Stage7Failure -ExpectedMessage '最终状态无效' -Action {
    Assert-Stage7CaptureCooldownEvidence -Metadata $leakedMetadata -Progress $progress
}

Write-Output '[FRAMEWORK_STAGE7_COOLDOWN_SELF_TEST_READY] 正例、回调计数、PlayerLoop 延迟、UTC、冷却、非有限数、双文件不一致、诊断模式、容器泄漏与完成时间越界负例均通过。'

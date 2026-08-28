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
$captureEndedUtc = $completedUtc.AddMilliseconds(10.0)
$metadata = [pscustomobject][ordered]@{
    schemaVersion = '3'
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
    captureEndedUtc = $captureEndedUtc.ToString('O')
}
$progress = [pscustomobject][ordered]@{
    schemaVersion = '3'
    captureId = $captureId
    captureMode = 'production'
    sequence = 3
    snapshot = 'memory-after-shutdown.snap'
    state = 'completed'
    startedUtc = $requestedUtc.ToString('O')
    completedUtc = $completedUtc.ToString('O')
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
    [Math]::Abs([double]$result.afterShutdownSettleSeconds - 2.1) -gt 0.000001) {
    throw '阶段7冷却证据正例没有返回已复算的沉降量。'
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

Write-Output '[FRAMEWORK_STAGE7_COOLDOWN_SELF_TEST_READY] 正例、帧数不足、非有限数、双文件不一致、诊断模式、容器泄漏与完成时间越界负例均通过。'

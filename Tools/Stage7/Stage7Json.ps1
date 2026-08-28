function ConvertFrom-Stage7Json {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$Json
    )

    $parameters = @{
        InputObject = $Json
    }
    if ((Get-Command ConvertFrom-Json).Parameters.ContainsKey('DateKind')) {
        $parameters.DateKind = 'String'
    }

    return ConvertFrom-Json @parameters
}

function ConvertTo-Stage7DateTimeOffset {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]$Value,
        [Parameter(Mandatory = $true)][string]$Description
    )

    if ($Value -is [DateTimeOffset]) {
        return [DateTimeOffset]$Value
    }
    if ($Value -is [DateTime]) {
        return [DateTimeOffset]::new([DateTime]$Value)
    }

    try {
        return [DateTimeOffset]::ParseExact(
            [string]$Value,
            'O',
            [Globalization.CultureInfo]::InvariantCulture)
    }
    catch {
        throw "$Description 不是 ISO 8601 往返格式。"
    }
}

function Get-Stage7RequiredProperty {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]$Value,
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $property = $Value.PSObject.Properties[$Name]
    if ($null -eq $property -or $null -eq $property.Value) {
        throw "$Description 缺少必需字段 $Name。"
    }

    return $property.Value
}

function Assert-Stage7SnapshotFinalizationEvidence {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]$Metadata,
        [Parameter(Mandatory = $true)]$Progress,
        [Parameter(Mandatory = $true)][string]$CaptureMode
    )

    $expectedSnapshotCount = switch -CaseSensitive ($CaptureMode) {
        'production' { 3; break }
        'production-baseline' { 3; break }
        'three-no-shutdown' { 3; break }
        'single-after-shutdown' { 1; break }
        default {
            throw "阶段7快照回调收尾证据不支持采集模式：$CaptureMode。"
        }
    }

    $metadataSchema = [string](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'schemaVersion' -Description '阶段7采集元数据')
    $progressSchema = [string](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'schemaVersion' -Description '阶段7快照进度')
    $metadataCaptureId = [string](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'captureId' -Description '阶段7采集元数据')
    $progressCaptureId = [string](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'captureId' -Description '阶段7快照进度')
    if ($metadataSchema -cne '4' -or
        $progressSchema -cne '4' -or
        [string](Get-Stage7RequiredProperty `
            -Value $Metadata -Name 'captureMode' -Description '阶段7采集元数据') -cne $CaptureMode -or
        [string](Get-Stage7RequiredProperty `
            -Value $Progress -Name 'captureMode' -Description '阶段7快照进度') -cne $CaptureMode -or
        [string]::IsNullOrWhiteSpace($metadataCaptureId) -or
        $progressCaptureId -cne $metadataCaptureId -or
        [string](Get-Stage7RequiredProperty `
            -Value $Progress -Name 'state' -Description '阶段7快照进度') -cne 'completed' -or
        [int](Get-Stage7RequiredProperty `
            -Value $Progress -Name 'sequence' -Description '阶段7快照进度') -ne $expectedSnapshotCount -or
        [string](Get-Stage7RequiredProperty `
            -Value $Progress -Name 'snapshot' -Description '阶段7快照进度') -cne
            'memory-after-shutdown.snap') {
        throw '阶段7快照回调收尾证据的版本、模式、身份或最终快照状态无效。'
    }

    $acceptedCallbackCount = [int](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'acceptedSnapshotCallbackCount' -Description '阶段7采集元数据')
    $completedFinalizationCount = [int](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'completedSnapshotFinalizationCount' -Description '阶段7采集元数据')
    $minimumFinalizationDelay = [long](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'minimumSnapshotFinalizationPlayerLoopDelay' -Description '阶段7采集元数据')
    $lastCallbackSequence = [long](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'lastSnapshotCallbackPlayerLoopSequence' -Description '阶段7采集元数据')
    $lastFinalizationSequence = [long](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'lastSnapshotFinalizationPlayerLoopSequence' -Description '阶段7采集元数据')
    $progressCallbackSequence = [long](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'callbackPlayerLoopSequence' -Description '阶段7快照进度')
    $progressFinalizationSequence = [long](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'finalizationPlayerLoopSequence' -Description '阶段7快照进度')
    $deferredLoopCount = [long](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'deferredPlayerLoopCount' -Description '阶段7快照进度')
    if ($acceptedCallbackCount -ne $expectedSnapshotCount -or
        $completedFinalizationCount -ne $expectedSnapshotCount -or
        $minimumFinalizationDelay -lt 1L -or
        $lastCallbackSequence -le 0L -or
        $lastFinalizationSequence -le $lastCallbackSequence -or
        $progressCallbackSequence -ne $lastCallbackSequence -or
        $progressFinalizationSequence -ne $lastFinalizationSequence -or
        $progressFinalizationSequence -le $progressCallbackSequence -or
        $deferredLoopCount -ne ($progressFinalizationSequence - $progressCallbackSequence) -or
        $deferredLoopCount -lt 1L -or
        $deferredLoopCount -lt $minimumFinalizationDelay) {
        throw '阶段7快照回调必须按模式完整接收，并至少延后一轮 PlayerLoop 才能完成主线程收尾。'
    }

    $metadataCallbackUtcText = [string](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'lastSnapshotCallbackReceivedUtc' -Description '阶段7采集元数据')
    $progressCallbackUtcText = [string](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'callbackReceivedUtc' -Description '阶段7快照进度')
    if ([string]::IsNullOrWhiteSpace($metadataCallbackUtcText) -or
        $progressCallbackUtcText -cne $metadataCallbackUtcText) {
        throw '阶段7最终快照回调 UTC 在元数据与进度证据中不一致。'
    }

    $callbackUtc = ConvertTo-Stage7DateTimeOffset `
        -Value $progressCallbackUtcText `
        -Description '阶段7最终快照回调接收时间'
    $startedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty `
            -Value $Progress -Name 'startedUtc' -Description '阶段7快照进度') `
        -Description '阶段7最终快照开始时间'
    $completedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty `
            -Value $Progress -Name 'completedUtc' -Description '阶段7快照进度') `
        -Description '阶段7最终快照收尾完成时间'
    $captureEndedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty `
            -Value $Metadata -Name 'captureEndedUtc' -Description '阶段7采集元数据') `
        -Description '阶段7采集结束时间'
    if ($callbackUtc -le $startedUtc -or
        $completedUtc -le $callbackUtc -or
        $captureEndedUtc -lt $completedUtc) {
        throw '阶段7最终快照请求、回调与主线程收尾的 UTC 审计顺序无效。'
    }

    return [pscustomobject][ordered]@{
        captureId = $metadataCaptureId
        expectedSnapshotCount = $expectedSnapshotCount
        acceptedSnapshotCallbackCount = $acceptedCallbackCount
        completedSnapshotFinalizationCount = $completedFinalizationCount
        minimumSnapshotFinalizationPlayerLoopDelay = $minimumFinalizationDelay
        finalDeferredPlayerLoopCount = $deferredLoopCount
        finalCallbackReceivedUtc = $callbackUtc.ToUniversalTime().ToString('O')
    }
}

function Assert-Stage7CaptureCooldownEvidence {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]$Metadata,
        [Parameter(Mandatory = $true)]$Progress
    )

    $expectedPeakFrames = 1
    $expectedShutdownFrames = 120
    $expectedShutdownSeconds = 2.0
    $metadataSchema = [string](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'schemaVersion' -Description '阶段7采集元数据')
    $progressSchema = [string](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'schemaVersion' -Description '阶段7快照进度')
    $metadataCaptureId = [string](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'captureId' -Description '阶段7采集元数据')
    $progressCaptureId = [string](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'captureId' -Description '阶段7快照进度')
    $captureMode = [string](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'captureMode' -Description '阶段7采集元数据')
    if ($metadataSchema -cne '4' -or
        $progressSchema -cne '4' -or
        $captureMode -cne 'production' -or
        [int](Get-Stage7RequiredProperty -Value $Metadata -Name 'shutdownInvocationCount' -Description '阶段7采集元数据') -ne 1 -or
        [int](Get-Stage7RequiredProperty -Value $Metadata -Name 'persistentContainersBeforeShutdown' -Description '阶段7采集元数据') -ne 3 -or
        [int](Get-Stage7RequiredProperty -Value $Metadata -Name 'persistentContainersAfterShutdown' -Description '阶段7采集元数据') -ne 0 -or
        [string](Get-Stage7RequiredProperty -Value $Progress -Name 'captureMode' -Description '阶段7快照进度') -cne $captureMode -or
        [int](Get-Stage7RequiredProperty -Value $Progress -Name 'shutdownInvocationCount' -Description '阶段7快照进度') -ne 1 -or
        [int](Get-Stage7RequiredProperty -Value $Progress -Name 'persistentContainersBeforeShutdown' -Description '阶段7快照进度') -ne 3 -or
        [int](Get-Stage7RequiredProperty -Value $Progress -Name 'persistentContainersAfterShutdown' -Description '阶段7快照进度') -ne 0 -or
        [string](Get-Stage7RequiredProperty -Value $Progress -Name 'serviceDisposeCompletedUtc' -Description '阶段7快照进度') -cne
            [string](Get-Stage7RequiredProperty -Value $Metadata -Name 'serviceDisposeCompletedUtc' -Description '阶段7采集元数据') -or
        [string]::IsNullOrWhiteSpace($metadataCaptureId) -or
        $progressCaptureId -cne $metadataCaptureId -or
        [int](Get-Stage7RequiredProperty -Value $Progress -Name 'sequence' -Description '阶段7快照进度') -ne 3 -or
        [string](Get-Stage7RequiredProperty -Value $Progress -Name 'snapshot' -Description '阶段7快照进度') -cne 'memory-after-shutdown.snap' -or
        [string](Get-Stage7RequiredProperty -Value $Progress -Name 'state' -Description '阶段7快照进度') -cne 'completed') {
        throw '阶段7采集元数据与最终快照进度的版本、身份或最终状态无效。'
    }

    $finalizationEvidence = Assert-Stage7SnapshotFinalizationEvidence `
        -Metadata $Metadata `
        -Progress $Progress `
        -CaptureMode $captureMode

    $requiredExactFields = [ordered]@{
        configuredAfterPeakSettleFrames = $expectedPeakFrames
        configuredAfterShutdownSettleFrames = $expectedShutdownFrames
    }
    foreach ($entry in $requiredExactFields.GetEnumerator()) {
        $metadataValue = [int](Get-Stage7RequiredProperty `
            -Value $Metadata -Name $entry.Key -Description '阶段7采集元数据')
        $progressValue = [int](Get-Stage7RequiredProperty `
            -Value $Progress -Name $entry.Key -Description '阶段7快照进度')
        if ($metadataValue -ne $entry.Value -or $progressValue -ne $metadataValue) {
            throw "阶段7冷却字段 $($entry.Key) 未锁定到要求值或两份证据不一致。"
        }
    }

    $configuredSeconds = [double](Get-Stage7RequiredProperty `
        -Value $Metadata -Name 'configuredAfterShutdownSettleSeconds' -Description '阶段7采集元数据')
    $progressConfiguredSeconds = [double](Get-Stage7RequiredProperty `
        -Value $Progress -Name 'configuredAfterShutdownSettleSeconds' -Description '阶段7快照进度')
    if ([double]::IsNaN($configuredSeconds) -or
        [double]::IsInfinity($configuredSeconds) -or
        [double]::IsNaN($progressConfiguredSeconds) -or
        [double]::IsInfinity($progressConfiguredSeconds) -or
        [Math]::Abs($configuredSeconds - $expectedShutdownSeconds) -gt 0.000001 -or
        [Math]::Abs($progressConfiguredSeconds - $configuredSeconds) -gt 0.000001) {
        throw '阶段7关闭后真实时间冷却阈值未锁定到 2.0 秒或两份证据不一致。'
    }

    $peakUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Metadata -Name 'peakSnapshotCompletedUtc' -Description '阶段7采集元数据') `
        -Description '阶段7峰值快照完成时间'
    $shutdownUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Metadata -Name 'shutdownCompletedUtc' -Description '阶段7采集元数据') `
        -Description '阶段7服务关闭完成时间'
    $serviceDisposeUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Metadata -Name 'serviceDisposeCompletedUtc' -Description '阶段7采集元数据') `
        -Description '阶段7性能服务释放完成时间'
    $requestedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Metadata -Name 'afterShutdownSnapshotRequestedUtc' -Description '阶段7采集元数据') `
        -Description '阶段7关闭后快照请求时间'
    $captureStartedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Metadata -Name 'captureStartedUtc' -Description '阶段7采集元数据') `
        -Description '阶段7采集开始时间'
    $captureEndedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Metadata -Name 'captureEndedUtc' -Description '阶段7采集元数据') `
        -Description '阶段7采集结束时间'
    $progressStartedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Progress -Name 'startedUtc' -Description '阶段7快照进度') `
        -Description '阶段7最终快照开始时间'
    $progressCompletedUtc = ConvertTo-Stage7DateTimeOffset `
        -Value (Get-Stage7RequiredProperty -Value $Progress -Name 'completedUtc' -Description '阶段7快照进度') `
        -Description '阶段7最终快照完成时间'
    if ($peakUtc -le $captureStartedUtc -or
        $serviceDisposeUtc -lt $peakUtc -or
        $shutdownUtc -lt $serviceDisposeUtc -or
        $shutdownUtc -le $peakUtc -or
        $requestedUtc -le $shutdownUtc -or
        $captureEndedUtc -le $requestedUtc -or
        $progressStartedUtc -ne $requestedUtc -or
        $progressCompletedUtc -le $progressStartedUtc -or
        $captureEndedUtc -lt $progressCompletedUtc) {
        throw '阶段7峰值、关闭、第三次请求和完成的 UTC 审计顺序无效。'
    }

    foreach ($field in @(
        'peakSnapshotCompletedUtc',
        'shutdownCompletedUtc',
        'afterShutdownSnapshotRequestedUtc')) {
        $metadataValue = [string](Get-Stage7RequiredProperty `
            -Value $Metadata -Name $field -Description '阶段7采集元数据')
        $progressValue = [string](Get-Stage7RequiredProperty `
            -Value $Progress -Name $field -Description '阶段7快照进度')
        if ($progressValue -cne $metadataValue) {
            throw "阶段7冷却 UTC 字段 $field 在两份证据中不一致。"
        }
    }

    $integerFields = @(
        'peakSnapshotCompletedUnityFrame',
        'shutdownCompletedUnityFrame',
        'afterShutdownSnapshotRequestedUnityFrame',
        'actualAfterShutdownSettleFrames'
    )
    foreach ($field in $integerFields) {
        $metadataValue = [int](Get-Stage7RequiredProperty `
            -Value $Metadata -Name $field -Description '阶段7采集元数据')
        $progressValue = [int](Get-Stage7RequiredProperty `
            -Value $Progress -Name $field -Description '阶段7快照进度')
        if ($progressValue -ne $metadataValue) {
            throw "阶段7冷却帧字段 $field 在两份证据中不一致。"
        }
    }

    $doubleFields = @(
        'peakSnapshotCompletedRealtimeSeconds',
        'shutdownCompletedRealtimeSeconds',
        'afterShutdownSnapshotRequestedRealtimeSeconds',
        'actualAfterShutdownSettleSeconds'
    )
    foreach ($field in $doubleFields) {
        $metadataValue = [double](Get-Stage7RequiredProperty `
            -Value $Metadata -Name $field -Description '阶段7采集元数据')
        $progressValue = [double](Get-Stage7RequiredProperty `
            -Value $Progress -Name $field -Description '阶段7快照进度')
        if ([double]::IsNaN($metadataValue) -or
            [double]::IsInfinity($metadataValue) -or
            [double]::IsNaN($progressValue) -or
            [double]::IsInfinity($progressValue) -or
            $metadataValue -le 0.0 -or
            $progressValue -le 0.0 -or
            [Math]::Abs($progressValue - $metadataValue) -gt 0.001) {
            throw "阶段7冷却单调时间字段 $field 无效或两份证据不一致。"
        }
    }

    $peakFrame = [int]$Metadata.peakSnapshotCompletedUnityFrame
    $shutdownFrame = [int]$Metadata.shutdownCompletedUnityFrame
    $requestedFrame = [int]$Metadata.afterShutdownSnapshotRequestedUnityFrame
    $actualFrames = [int]$Metadata.actualAfterShutdownSettleFrames
    $peakRealtime = [double]$Metadata.peakSnapshotCompletedRealtimeSeconds
    $shutdownRealtime = [double]$Metadata.shutdownCompletedRealtimeSeconds
    $requestedRealtime = [double]$Metadata.afterShutdownSnapshotRequestedRealtimeSeconds
    $actualSeconds = [double]$Metadata.actualAfterShutdownSettleSeconds
    $computedFrames = $requestedFrame - $shutdownFrame
    $computedSeconds = $requestedRealtime - $shutdownRealtime
    if (($shutdownFrame - $peakFrame) -lt $expectedPeakFrames -or
        $shutdownRealtime -le $peakRealtime -or
        $requestedRealtime -le $shutdownRealtime -or
        $computedFrames -ne $actualFrames -or
        $actualFrames -lt $expectedShutdownFrames -or
        [Math]::Abs($computedSeconds - $actualSeconds) -gt 0.001 -or
        $actualSeconds -lt $expectedShutdownSeconds) {
        throw '阶段7峰值回调退场或关闭后帧数与单调真实时间冷却证据不足。'
    }

    return [pscustomobject][ordered]@{
        captureId = $metadataCaptureId
        peakToShutdownFrames = $shutdownFrame - $peakFrame
        afterShutdownSettleFrames = $actualFrames
        afterShutdownSettleSeconds = $actualSeconds
        finalSnapshotCompletedUtc = $progressCompletedUtc.ToUniversalTime().ToString('O')
        finalDeferredPlayerLoopCount = $finalizationEvidence.finalDeferredPlayerLoopCount
    }
}

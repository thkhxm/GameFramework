[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [Parameter(Mandatory = $true)]
    [string]$PlayerPath,

    [string]$BuildReportPath = '',

    [ValidateRange(60, 3600)]
    [int]$PlayerTimeoutSeconds = 900,

    [ValidateRange(10, 600)]
    [int]$SnapshotTimeoutSeconds = 60,

    [ValidateRange(3, 5)]
    [int]$AttemptsPerMode = 3,

    [string]$OutputRoot = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot 'Stage7WindowsPlayerCaptureProcess.ps1')
. (Join-Path $PSScriptRoot 'Stage7Json.ps1')
. (Join-Path $PSScriptRoot 'Stage7ResourceState.ps1')
$pathContractScript = Join-Path $PSScriptRoot '..\CI\FrameworkPathContracts.ps1'
if (-not (Test-Path -LiteralPath $pathContractScript -PathType Leaf)) {
    throw "阶段7诊断矩阵缺少共享路径与 Git 状态合同：$pathContractScript。"
}
. $pathContractScript
$frozenGitStatusExcludedRelativePaths = @(
    Get-FrameworkFrozenGitStatusExcludedRelativePaths)

function Resolve-RequiredFile {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Description
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Description 不存在：$Path。"
    }

    return (Resolve-Path -LiteralPath $Path).Path
}

function Read-RequiredTextProperty {
    param(
        [Parameter(Mandatory = $true)]$Value,
        [Parameter(Mandatory = $true)][string]$Name,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $property = $Value.PSObject.Properties[$Name]
    if ($null -eq $property -or [string]::IsNullOrWhiteSpace([string]$property.Value)) {
        throw "$Description 缺少非空字段 $Name。"
    }

    return [string]$property.Value
}

function Read-RequiredTextPropertyAlias {
    param(
        [Parameter(Mandatory = $true)]$Value,
        [Parameter(Mandatory = $true)][string[]]$Names,
        [Parameter(Mandatory = $true)][string]$Description
    )

    foreach ($name in $Names) {
        $property = $Value.PSObject.Properties[$name]
        if ($null -ne $property -and
            -not [string]::IsNullOrWhiteSpace([string]$property.Value)) {
            return [string]$property.Value
        }
    }

    throw "$Description 缺少任一非空字段：$($Names -join '、')。"
}

function Assert-PathInsideRoot {
    param(
        [Parameter(Mandatory = $true)][string]$Candidate,
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $candidatePath = [IO.Path]::GetFullPath($Candidate).TrimEnd('\', '/')
    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $prefix = $rootPath + [IO.Path]::DirectorySeparatorChar
    if (-not $candidatePath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "$Description 不在允许根目录内：$candidatePath。"
    }

    return $candidatePath
}

function Read-DiagnosticResult {
    param(
        [Parameter(Mandatory = $true)][string]$Mode,
        [Parameter(Mandatory = $true)][int]$Attempt,
        [Parameter(Mandatory = $true)][string]$Directory,
        [Parameter(Mandatory = $true)][int]$ExpectedSequence,
        [Parameter(Mandatory = $true)][bool]$ProcessCompleted,
        [Parameter(Mandatory = $true)][bool]$EvidenceValid,
        [Parameter(Mandatory = $true)][AllowEmptyString()][string]$FailureMessage
    )

    $progressPath = Join-Path $Directory 'snapshot-progress.json'
    $timeoutPath = Join-Path $Directory 'snapshot-timeout.json'
    $metadataPath = Join-Path $Directory 'capture-metadata.json'
    $playerLogPath = Join-Path $Directory 'player.log'
    $timedOut = Test-Path -LiteralPath $timeoutPath -PathType Leaf
    $progress = if (Test-Path -LiteralPath $progressPath -PathType Leaf) {
        ConvertFrom-Stage7Json -Json (
            Get-Content -LiteralPath $progressPath -Raw -Encoding UTF8)
    }
    else {
        $null
    }
    $metadata = if (Test-Path -LiteralPath $metadataPath -PathType Leaf) {
        ConvertFrom-Stage7Json -Json (
            Get-Content -LiteralPath $metadataPath -Raw -Encoding UTF8)
    }
    else {
        $null
    }
    $playerLogText = if (Test-Path -LiteralPath $playerLogPath -PathType Leaf) {
        Get-Content -LiteralPath $playerLogPath -Raw -Encoding UTF8
    }
    else {
        ''
    }

    if ($null -eq $progress -or
        [string]$progress.schemaVersion -cne '4' -or
        [string]$progress.captureMode -cne $Mode -or
        [string]::IsNullOrWhiteSpace([string]$progress.captureId) -or
        $playerLogText -notmatch
            "\[FRAMEWORK_STAGE7_DIAGNOSTIC_MODE_READY\] mode=$([Regex]::Escape($Mode)) captureId=$([Regex]::Escape([string]$progress.captureId))") {
        throw "诊断模式 $Mode 第 $Attempt 次运行没有证明模式参数已在 Player 内生效。"
    }

    $shutdownExpected = $Mode -cne 'three-no-shutdown'
    if ($shutdownExpected) {
        if ([int]$progress.shutdownInvocationCount -ne 1 -or
            [int]$progress.persistentContainersBeforeShutdown -ne 3 -or
            [int]$progress.persistentContainersAfterShutdown -ne 0 -or
            [string]::IsNullOrWhiteSpace([string]$progress.serviceDisposeCompletedUtc)) {
            throw "诊断模式 $Mode 第 $Attempt 次运行没有证明性能服务按 3 到 0 关闭并释放。"
        }
    }
    elseif ([int]$progress.shutdownInvocationCount -ne 0 -or
        [int]$progress.persistentContainersBeforeShutdown -ne 0 -or
        [int]$progress.persistentContainersAfterShutdown -ne 0 -or
        -not [string]::IsNullOrWhiteSpace([string]$progress.serviceDisposeCompletedUtc) -or
        [string]::IsNullOrWhiteSpace([string]$progress.diagnosticNoShutdownAnchorUtc) -or
        [int]$progress.diagnosticNoShutdownAnchorUnityFrame -le
            [int]$progress.peakSnapshotCompletedUnityFrame -or
        [int]$progress.diagnosticNoShutdownAnchorUnityFrame -
            [int]$progress.peakSnapshotCompletedUnityFrame -ne 2 -or
        [double]$progress.diagnosticNoShutdownAnchorRealtimeSeconds -le
            [double]$progress.peakSnapshotCompletedRealtimeSeconds -or
        [int]$progress.afterShutdownSnapshotRequestedUnityFrame -
            [int]$progress.diagnosticNoShutdownAnchorUnityFrame -lt 120 -or
        [double]$progress.afterShutdownSnapshotRequestedRealtimeSeconds -
            [double]$progress.diagnosticNoShutdownAnchorRealtimeSeconds -lt 2.0) {
        throw "诊断模式 $Mode 第 $Attempt 次运行没有形成等价沉降锚点或意外释放了性能服务。"
    }

    if ($timedOut) {
        $timeout = ConvertFrom-Stage7Json -Json (
            Get-Content -LiteralPath $timeoutPath -Raw -Encoding UTF8)
        $partialSnapshotPath = Join-Path $Directory 'memory-after-shutdown.tmpsnap'
        $finalSnapshotPath = Join-Path $Directory 'memory-after-shutdown.snap'
        $lastBeginIndex = $playerLogText.LastIndexOf(
            '[FRAMEWORK_STAGE7_SNAPSHOT_BEGIN]',
            [StringComparison]::Ordinal)
        $lastSnapshotLog = if ($lastBeginIndex -ge 0) {
            $playerLogText.Substring($lastBeginIndex)
        }
        else {
            ''
        }
        if ([string]$timeout.state -cne 'timed-out' -or
            [string]$timeout.captureId -cne [string]$progress.captureId -or
            [string]$timeout.captureMode -cne $Mode -or
            [int]$timeout.sequence -ne $ExpectedSequence -or
            [string]$timeout.snapshot -cne 'memory-after-shutdown.snap' -or
            [double]$timeout.elapsedSeconds -lt $SnapshotTimeoutSeconds -or
            $timeout.partialSnapshotExists -isnot [bool] -or
            -not [bool]$timeout.partialSnapshotExists -or
            [string]$timeout.partialSnapshotPath -cne $partialSnapshotPath -or
            [long]$timeout.partialSnapshotBytes -le 0L -or
            [string]$timeout.partialSnapshotSha256 -cnotmatch '^[0-9a-f]{64}$' -or
            [string]$timeout.partialSnapshotFooterHex -ceq 'aecdcdab' -or
            -not (Test-Path -LiteralPath $partialSnapshotPath -PathType Leaf) -or
            (Get-Item -LiteralPath $partialSnapshotPath).Length -ne
                [long]$timeout.partialSnapshotBytes -or
            (Test-Path -LiteralPath $finalSnapshotPath -PathType Leaf) -or
            $lastSnapshotLog -notmatch 'MemoryCapture: Managed Stacks' -or
            $lastSnapshotLog -match 'MemoryCapture: Managed Metadata' -or
            $lastSnapshotLog -match '\[FRAMEWORK_STAGE7_SNAPSHOT_READY\]' -or
            $lastSnapshotLog -match '\[FRAMEWORK_STAGE7_PLAYER_CAPTURE_FAILED\]' -or
            $lastSnapshotLog -match '\[FRAMEWORK_STAGE7_DIAGNOSTIC_CAPTURE_READY\]') {
            throw "诊断模式 $Mode 的快照超时证据不完整。"
        }
    }

    if ($ProcessCompleted) {
        if ($null -eq $progress -or
            [int]$progress.sequence -ne $ExpectedSequence -or
            [string]$progress.snapshot -cne 'memory-after-shutdown.snap' -or
            [string]$progress.state -cne 'completed' -or
            $null -eq $metadata -or
            [string]$metadata.schemaVersion -cne '4' -or
            [string]$metadata.captureMode -cne $Mode -or
            [string]$metadata.captureId -cne [string]$progress.captureId -or
            $playerLogText -notmatch
                "\[FRAMEWORK_STAGE7_DIAGNOSTIC_CAPTURE_READY\] mode=$([Regex]::Escape($Mode))" -or
            $playerLogText -match '\[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY\]') {
            throw "诊断模式 $Mode 退出成功但没有形成独立诊断证据闭包。"
        }

        $snapshotFinalizationEvidence = Assert-Stage7SnapshotFinalizationEvidence `
            -Metadata $metadata `
            -Progress $progress `
            -CaptureMode $Mode

        if ($shutdownExpected) {
            if ([int]$metadata.shutdownInvocationCount -ne 1 -or
                [int]$metadata.persistentContainersBeforeShutdown -ne 3 -or
                [int]$metadata.persistentContainersAfterShutdown -ne 0 -or
                [string]::IsNullOrWhiteSpace([string]$metadata.serviceDisposeCompletedUtc)) {
                throw "诊断模式 $Mode 成功退出但性能服务关闭元数据无效。"
            }
        }
        elseif ([int]$metadata.shutdownInvocationCount -ne 0 -or
            -not [string]::IsNullOrWhiteSpace([string]$metadata.serviceDisposeCompletedUtc)) {
            throw "诊断模式 $Mode 成功退出但错误地执行了性能服务关闭。"
        }

        $requiredSnapshots = if ($Mode -ceq 'single-after-shutdown') {
            @('memory-after-shutdown.snap')
        }
        else {
            @('memory-steady.snap', 'memory-peak.snap', 'memory-after-shutdown.snap')
        }
        foreach ($snapshotName in $requiredSnapshots) {
            $snapshotPath = Join-Path $Directory $snapshotName
            if (-not (Test-Path -LiteralPath $snapshotPath -PathType Leaf) -or
                (Get-Item -LiteralPath $snapshotPath).Length -le 0L) {
                throw "诊断模式 $Mode 缺少非空快照：$snapshotName。"
            }
        }
        if ($Mode -ceq 'single-after-shutdown') {
            foreach ($forbiddenSnapshotName in @('memory-steady.snap', 'memory-peak.snap')) {
                if (Test-Path -LiteralPath (Join-Path $Directory $forbiddenSnapshotName)) {
                    throw "诊断模式 $Mode 不得生成快照：$forbiddenSnapshotName。"
                }
            }
        }
        if (@(Get-ChildItem -LiteralPath $Directory -Filter '*.tmpsnap' -File).Count -gt 0) {
            throw "诊断模式 $Mode 成功退出后仍存在未完成的临时快照。"
        }
    }
    elseif (-not $timedOut) {
        throw "诊断模式 $Mode 失败但没有生成快照超时证据：$FailureMessage"
    }

    return [pscustomobject][ordered]@{
        mode = $Mode
        attempt = $Attempt
        completed = $ProcessCompleted
        timedOut = $timedOut
        evidenceValid = $EvidenceValid
        ledgerCanonical = $EvidenceValid
        expectedSequence = $ExpectedSequence
        observedSequence = if ($null -eq $progress) { 0 } else { [int]$progress.sequence }
        observedState = if ($null -eq $progress) { '' } else { [string]$progress.state }
        failure = $FailureMessage
        outputDirectory = $Directory
    }
}

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$resolvedPlayer = Resolve-RequiredFile -Path $PlayerPath -Description '阶段7诊断 Windows Player'
$sourceRevision = (& git -C $resolvedProject rev-parse HEAD | Out-String).Trim().ToLowerInvariant()
if ($LASTEXITCODE -ne 0 -or $sourceRevision -cnotmatch '^[0-9a-f]{40}$') {
    throw '无法取得阶段7诊断使用的当前 Git 修订号。'
}
$workingTreeStatus = @(Get-FrameworkGitStatus `
        -ProjectRoot $resolvedProject `
        -UntrackedFiles all `
        -ExcludedRelativePaths $frozenGitStatusExcludedRelativePaths)
if ($workingTreeStatus.Count -ne 0) {
    throw '阶段7诊断必须从干净 Git 工作区运行。'
}

$controllerPath = Resolve-RequiredFile `
    -Path (Join-Path $resolvedProject 'Assets\Game\AOT\Performance\Jobs\Stage7PlayerCaptureController.cs') `
    -Description '阶段7诊断控制器源码'
$controllerSha256 = (Get-FileHash -LiteralPath $controllerPath -Algorithm SHA256).Hash.ToLowerInvariant()
$playerSha256 = (Get-FileHash -LiteralPath $resolvedPlayer -Algorithm SHA256).Hash.ToLowerInvariant()
$playerDirectory = Split-Path -Parent $resolvedPlayer
$playerName = [IO.Path]::GetFileNameWithoutExtension($resolvedPlayer)
$playerDataDirectory = Join-Path $playerDirectory "${playerName}_Data"
if ([IO.Path]::GetExtension($resolvedPlayer) -cne '.exe' -or
    -not (Test-Path -LiteralPath $playerDataDirectory -PathType Container)) {
    throw '阶段7诊断只接受具有同名 Data 目录的 Windows Player。'
}
$gameAssemblyPath = Resolve-RequiredFile `
    -Path (Join-Path $playerDirectory 'GameAssembly.dll') `
    -Description '阶段7诊断 Windows IL2CPP GameAssembly'
$unityPlayerPath = Resolve-RequiredFile `
    -Path (Join-Path $playerDirectory 'UnityPlayer.dll') `
    -Description '阶段7诊断 UnityPlayer 原生引擎'
$globalMetadataPath = Resolve-RequiredFile `
    -Path (Join-Path $playerDataDirectory 'il2cpp_data\Metadata\global-metadata.dat') `
    -Description '阶段7诊断 Windows IL2CPP global-metadata'
$embeddedManifestPath = Resolve-RequiredFile `
    -Path (Join-Path $playerDataDirectory 'StreamingAssets\tgf\BuildManifest.json') `
    -Description '阶段7诊断 Windows Player 内嵌 BuildManifest'

if ([string]::IsNullOrWhiteSpace($BuildReportPath)) {
    $BuildReportPath = Join-Path $resolvedProject 'Artifacts\BuildReports\development-windows.json'
}
elseif (-not [IO.Path]::IsPathRooted($BuildReportPath)) {
    $BuildReportPath = Join-Path $resolvedProject $BuildReportPath
}
$resolvedBuildReport = Resolve-RequiredFile `
    -Path $BuildReportPath `
    -Description '阶段7诊断 BuildReport'
$buildReportSha256 = (Get-FileHash -LiteralPath $resolvedBuildReport -Algorithm SHA256).Hash.ToLowerInvariant()
$buildReport = Get-Content -LiteralPath $resolvedBuildReport -Raw -Encoding UTF8 |
    ConvertFrom-Json -Depth 16
$reportedRevision = Read-RequiredTextProperty `
    -Value $buildReport `
    -Name 'sourceRevision' `
    -Description '阶段7诊断 BuildReport'
$reportedOutput = [IO.Path]::GetFullPath((Read-RequiredTextProperty `
            -Value $buildReport `
            -Name 'actualOutputPath' `
            -Description '阶段7诊断 BuildReport'))
$buildNumber = Read-RequiredTextProperty `
    -Value $buildReport `
    -Name 'buildNumber' `
    -Description '阶段7诊断 BuildReport'
$manifestSha256 = (Read-RequiredTextPropertyAlias `
        -Value $buildReport `
        -Names @('buildManifestSha256', 'manifestSha256') `
        -Description '阶段7诊断 BuildReport').ToLowerInvariant()
$projectVersionText = Get-Content `
    -LiteralPath (Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt') `
    -Raw `
    -Encoding UTF8
if ($projectVersionText -notmatch '(?m)^m_EditorVersion:\s*(?<version>\S+)\s*$') {
    throw '阶段7诊断无法读取项目 Unity 版本。'
}
$projectUnityVersion = [string]$Matches.version
$buildOptions = @(
    ([string]$buildReport.buildOptions -split ',') |
        ForEach-Object { $_.Trim() } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
$requiredBuildOptions = @('Development', 'Il2CPP', 'ConnectWithProfiler')
$embeddedManifest = Get-Content -LiteralPath $embeddedManifestPath -Raw -Encoding UTF8 |
    ConvertFrom-Json -Depth 16
if ([int]$buildReport.schemaVersion -ne 2 -or
    [string]$buildReport.profileId -cne 'development-windows' -or
    [string]$buildReport.result -cne 'Succeeded' -or
    [string]$buildReport.target -cne 'Windows64' -or
    [string]$buildReport.actualPlatform -cne 'StandaloneWindows64' -or
    $buildReport.platformMatches -isnot [bool] -or
    -not [bool]$buildReport.platformMatches -or
    [string]$buildReport.unityVersion -cne $projectUnityVersion -or
    [int]$buildReport.totalErrors -ne 0 -or
    $buildReport.outputPathMatches -isnot [bool] -or
    -not [bool]$buildReport.outputPathMatches -or
    @($requiredBuildOptions | Where-Object { $buildOptions -cnotcontains $_ }).Count -gt 0 -or
    $reportedRevision -cne $sourceRevision -or
    -not [string]::Equals($reportedOutput, $resolvedPlayer, [StringComparison]::OrdinalIgnoreCase) -or
    $manifestSha256 -cnotmatch '^[0-9a-f]{64}$' -or
    $buildReport.connectWithProfiler -isnot [bool] -or
    -not [bool]$buildReport.connectWithProfiler) {
    throw '阶段7诊断 Player、BuildReport、当前源码或 Profiler 构建身份不一致。'
}
if ([string]$embeddedManifest.profileId -cne 'development-windows' -or
    [string]$embeddedManifest.sourceRevision -cne $sourceRevision -or
    [string]$embeddedManifest.buildNumber -cne $buildNumber -or
    [string]$embeddedManifest.manifestSha256 -cne $manifestSha256 -or
    [string]::IsNullOrWhiteSpace([string]$embeddedManifest.resourceVersion)) {
    throw '阶段7诊断 Player 内嵌 BuildManifest 与 BuildReport 或当前源码不一致。'
}

$gameAssemblySha256 =
    (Get-FileHash -LiteralPath $gameAssemblyPath -Algorithm SHA256).Hash.ToLowerInvariant()
$unityPlayerSha256 =
    (Get-FileHash -LiteralPath $unityPlayerPath -Algorithm SHA256).Hash.ToLowerInvariant()
$globalMetadataSha256 =
    (Get-FileHash -LiteralPath $globalMetadataPath -Algorithm SHA256).Hash.ToLowerInvariant()
$embeddedManifestFileSha256 =
    (Get-FileHash -LiteralPath $embeddedManifestPath -Algorithm SHA256).Hash.ToLowerInvariant()

$allowedOutputRoot = Join-Path $resolvedProject 'Artifacts\Stage7\Diagnostics'
if ([string]::IsNullOrWhiteSpace($OutputRoot)) {
    $OutputRoot = Join-Path $allowedOutputRoot $sourceRevision
}
elseif (-not [IO.Path]::IsPathRooted($OutputRoot)) {
    $OutputRoot = Join-Path $resolvedProject $OutputRoot
}
$resolvedOutputRoot = Assert-PathInsideRoot `
    -Candidate $OutputRoot `
    -Root $allowedOutputRoot `
    -Description '阶段7诊断输出目录'
if (Test-Path -LiteralPath $resolvedOutputRoot) {
    if (@(Get-ChildItem -LiteralPath $resolvedOutputRoot -Force).Count -gt 0) {
        throw "阶段7诊断输出目录必须为空：$resolvedOutputRoot。"
    }
}
else {
    New-Item -ItemType Directory -Path $resolvedOutputRoot -Force | Out-Null
}

$results = [Collections.Generic.List[object]]::new()
$modeOrder = @('production-baseline', 'three-no-shutdown', 'single-after-shutdown')
for ($attempt = 1; $attempt -le $AttemptsPerMode; $attempt++) {
    for ($modeOffset = 0; $modeOffset -lt $modeOrder.Count; $modeOffset++) {
        $modeIndex = (($attempt - 1) + $modeOffset) % $modeOrder.Count
        $mode = $modeOrder[$modeIndex]
        $modeRoot = Join-Path $resolvedOutputRoot $mode
        New-Item -ItemType Directory -Path $modeRoot -Force | Out-Null
        $modeDirectory = Join-Path $modeRoot ('attempt-{0:D2}' -f $attempt)
        New-Item -ItemType Directory -Path $modeDirectory -Force | Out-Null
        $expectedSequence = if ($mode -ceq 'single-after-shutdown') { 1 } else { 3 }
        $expectedSnapshotNames = if ($expectedSequence -eq 1) {
            @('memory-after-shutdown.snap')
        }
        else {
            @('memory-steady.snap', 'memory-peak.snap', 'memory-after-shutdown.snap')
        }
        $resourceStateRoot = Join-Path $modeDirectory 'resource-state'
        New-Stage7HistoricalResourceLedgerFixture `
            -StateRoot $resourceStateRoot `
            -ExpectedBuiltInVersion ([string]$embeddedManifest.resourceVersion) | Out-Null
        $arguments = @(
            '-logFile', (Join-Path $modeDirectory 'player.log'),
            '-tgfStage7Capture',
            '-tgfStage7Output', $modeDirectory,
            '-tgfStage7SourceRevision', $sourceRevision,
            '-tgfStage7BuildProfile', 'development-windows',
            '-tgfStage7BuildNumber', $buildNumber,
            '-tgfStage7BuildManifestSha256', $manifestSha256,
            '-tgfStage7AutoconnectProfiler',
            '-tgfStage7DiagnosticMode', $mode,
            '-stage3StateRoot', $resourceStateRoot
        )
        $completed = $false
        $ledgerCanonical = $true
        $failure = ''
        try {
            Invoke-PlayerCapture `
                -ExecutablePath $resolvedPlayer `
                -Arguments $arguments `
                -StandardOutputPath (Join-Path $modeDirectory 'player.stdout.log') `
                -StandardErrorPath (Join-Path $modeDirectory 'player.stderr.log') `
                -SnapshotProgressPath (Join-Path $modeDirectory 'snapshot-progress.json') `
                -SnapshotTimeoutReportPath (Join-Path $modeDirectory 'snapshot-timeout.json') `
                -Timeout $PlayerTimeoutSeconds `
                -SnapshotTimeout $SnapshotTimeoutSeconds `
                -ExpectedCaptureMode $mode `
                -ExpectedSnapshotNames $expectedSnapshotNames
            $completed = $true
        }
        catch {
            $failure = $_.Exception.Message
        }

        try {
            Assert-Stage7OfflineResourceLedgerCanonical `
                -StateRoot $resourceStateRoot `
                -ExpectedBuiltInVersion ([string]$embeddedManifest.resourceVersion) | Out-Null
        }
        catch {
            $ledgerCanonical = $false
            $ledgerFailure = $_.Exception.Message
            $failure = if ([string]::IsNullOrWhiteSpace($failure)) {
                $ledgerFailure
            }
            else {
                $failure + '；' + $ledgerFailure
            }
        }

        $results.Add((Read-DiagnosticResult `
                -Mode $mode `
                -Attempt $attempt `
                -Directory $modeDirectory `
                -ExpectedSequence $expectedSequence `
                -ProcessCompleted $completed `
                -EvidenceValid $ledgerCanonical `
                -FailureMessage $failure))
    }
}

$modeSummaries = foreach ($mode in @(
        'production-baseline',
        'three-no-shutdown',
        'single-after-shutdown')) {
    $modeResults = @($results | Where-Object { $_.mode -ceq $mode })
    $invalidEvidenceCount = @($modeResults | Where-Object { -not $_.evidenceValid }).Count
    $completedCount = @($modeResults | Where-Object { $_.evidenceValid -and $_.completed }).Count
    $timedOutCount = @($modeResults | Where-Object { $_.evidenceValid -and $_.timedOut }).Count
    $state = if ($invalidEvidenceCount -gt 0) {
        'invalid'
    }
    elseif ($completedCount -eq $AttemptsPerMode) {
        'completed'
    }
    elseif ($timedOutCount -eq $AttemptsPerMode) {
        'timed-out'
    }
    else {
        'inconsistent'
    }
    [pscustomobject][ordered]@{
        mode = $mode
        state = $state
        completedCount = $completedCount
        timedOutCount = $timedOutCount
        invalidEvidenceCount = $invalidEvidenceCount
        attempts = $AttemptsPerMode
    }
}
$baselineState = [string]$modeSummaries[0].state
$threeState = [string]$modeSummaries[1].state
$singleState = [string]$modeSummaries[2].state
$classification = if (@($modeSummaries | Where-Object {
            $_.state -ceq 'invalid' -or $_.state -ceq 'inconsistent'
        }).Count -gt 0) {
    'inconclusive'
}
elseif ($baselineState -ceq 'completed') {
    'baseline-not-reproduced'
}
elseif ($threeState -ceq 'timed-out' -and $singleState -ceq 'completed') {
    'same-process-third-snapshot-stall'
}
elseif ($threeState -ceq 'completed' -and $singleState -ceq 'timed-out') {
    'shutdown-state-snapshot-stall'
}
elseif ($threeState -ceq 'timed-out' -and $singleState -ceq 'timed-out') {
    'combined-or-shared-snapshot-stall'
}
else {
    'third-snapshot-shutdown-interaction-stall'
}

$reportPath = Join-Path $resolvedOutputRoot 'diagnostic-matrix.json'
[ordered]@{
    schemaVersion = 2
    sourceRevision = $sourceRevision
    playerPath = $resolvedPlayer
    playerSha256 = $playerSha256
    gameAssemblyPath = $gameAssemblyPath
    gameAssemblySha256 = $gameAssemblySha256
    unityPlayerPath = $unityPlayerPath
    unityPlayerSha256 = $unityPlayerSha256
    globalMetadataPath = $globalMetadataPath
    globalMetadataSha256 = $globalMetadataSha256
    embeddedManifestPath = $embeddedManifestPath
    embeddedManifestFileSha256 = $embeddedManifestFileSha256
    controllerPath = $controllerPath
    controllerSha256 = $controllerSha256
    buildReportPath = $resolvedBuildReport
    buildReportSha256 = $buildReportSha256
    unityVersion = $projectUnityVersion
    scriptingBackend = 'IL2CPP'
    snapshotTimeoutSeconds = $SnapshotTimeoutSeconds
    attemptsPerMode = $AttemptsPerMode
    classification = $classification
    modeSummaries = @($modeSummaries)
    results = @($results)
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $reportPath -Encoding UTF8

if ($classification -ceq 'inconclusive') {
    throw "阶段7诊断矩阵存在无效证据或重复运行结果不一致，拒绝归因：$reportPath。"
}
Write-Output (
    "[FRAMEWORK_STAGE7_DIAGNOSTIC_MATRIX_READY] classification=$classification " +
    "report=$reportPath")

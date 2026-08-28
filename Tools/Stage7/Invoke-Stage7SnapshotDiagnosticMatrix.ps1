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

    [string]$OutputRoot = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot 'Stage7WindowsPlayerCaptureProcess.ps1')
. (Join-Path $PSScriptRoot 'Stage7Json.ps1')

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
        [Parameter(Mandatory = $true)][string]$Directory,
        [Parameter(Mandatory = $true)][int]$ExpectedSequence,
        [Parameter(Mandatory = $true)][bool]$ProcessCompleted,
        [Parameter(Mandatory = $true)][string]$FailureMessage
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

    if ($timedOut) {
        $timeout = ConvertFrom-Stage7Json -Json (
            Get-Content -LiteralPath $timeoutPath -Raw -Encoding UTF8)
        if ([string]$timeout.state -cne 'timed-out' -or
            [int]$timeout.sequence -ne $ExpectedSequence -or
            [string]$timeout.snapshot -cne 'memory-after-shutdown.snap' -or
            [double]$timeout.elapsedSeconds -lt $SnapshotTimeoutSeconds) {
            throw "诊断模式 $Mode 的快照超时证据不完整。"
        }
    }

    if ($ProcessCompleted) {
        if ($null -eq $progress -or
            [int]$progress.sequence -ne $ExpectedSequence -or
            [string]$progress.snapshot -cne 'memory-after-shutdown.snap' -or
            [string]$progress.state -cne 'completed' -or
            $null -eq $metadata -or
            [string]$metadata.schemaVersion -cne '3' -or
            [string]$metadata.captureMode -cne $Mode -or
            [string]$metadata.captureId -cne [string]$progress.captureId -or
            $playerLogText -notmatch
                "\[FRAMEWORK_STAGE7_DIAGNOSTIC_CAPTURE_READY\] mode=$([Regex]::Escape($Mode))" -or
            $playerLogText -match '\[FRAMEWORK_STAGE7_PLAYER_CAPTURE_READY\]') {
            throw "诊断模式 $Mode 退出成功但没有形成独立诊断证据闭包。"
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
    }
    elseif (-not $timedOut) {
        throw "诊断模式 $Mode 失败但没有生成快照超时证据：$FailureMessage"
    }

    return [ordered]@{
        mode = $Mode
        completed = $ProcessCompleted
        timedOut = $timedOut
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
$workingTreeStatus = (& git -C $resolvedProject status --porcelain --untracked-files=all | Out-String).Trim()
if ($LASTEXITCODE -ne 0 -or -not [string]::IsNullOrWhiteSpace($workingTreeStatus)) {
    throw '阶段7诊断必须从干净 Git 工作区运行。'
}

$controllerPath = Resolve-RequiredFile `
    -Path (Join-Path $resolvedProject 'Assets\Game\AOT\Performance\Jobs\Stage7PlayerCaptureController.cs') `
    -Description '阶段7诊断控制器源码'
$controllerSha256 = (Get-FileHash -LiteralPath $controllerPath -Algorithm SHA256).Hash.ToLowerInvariant()
$playerSha256 = (Get-FileHash -LiteralPath $resolvedPlayer -Algorithm SHA256).Hash.ToLowerInvariant()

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
if ($reportedRevision -cne $sourceRevision -or
    -not [string]::Equals($reportedOutput, $resolvedPlayer, [StringComparison]::OrdinalIgnoreCase) -or
    $manifestSha256 -cnotmatch '^[0-9a-f]{64}$' -or
    $buildReport.connectWithProfiler -isnot [bool] -or
    -not [bool]$buildReport.connectWithProfiler) {
    throw '阶段7诊断 Player、BuildReport、当前源码或 Profiler 构建身份不一致。'
}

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
foreach ($mode in @('production-baseline', 'three-no-shutdown', 'single-after-shutdown')) {
    $modeDirectory = Join-Path $resolvedOutputRoot $mode
    New-Item -ItemType Directory -Path $modeDirectory -Force | Out-Null
    $expectedSequence = if ($mode -ceq 'single-after-shutdown') { 1 } else { 3 }
    $expectedSnapshotNames = if ($expectedSequence -eq 1) {
        @('memory-after-shutdown.snap')
    }
    else {
        @('memory-steady.snap', 'memory-peak.snap', 'memory-after-shutdown.snap')
    }
    $arguments = @(
        '-logFile', (Join-Path $modeDirectory 'player.log'),
        '-tgfStage7Capture',
        '-tgfStage7Output', $modeDirectory,
        '-tgfStage7SourceRevision', $sourceRevision,
        '-tgfStage7BuildProfile', 'development-windows',
        '-tgfStage7BuildNumber', $buildNumber,
        '-tgfStage7BuildManifestSha256', $manifestSha256,
        '-tgfStage7AutoconnectProfiler',
        '-tgfStage7DiagnosticMode', $mode
    )
    $completed = $false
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
            -ExpectedSnapshotNames $expectedSnapshotNames
        $completed = $true
    }
    catch {
        $failure = $_.Exception.Message
    }

    $results.Add((Read-DiagnosticResult `
            -Mode $mode `
            -Directory $modeDirectory `
            -ExpectedSequence $expectedSequence `
            -ProcessCompleted $completed `
            -FailureMessage $failure))
}

$baselineResult = $results[0]
$threeResult = $results[1]
$singleResult = $results[2]
$classification = if ($baselineResult.completed) {
    'baseline-not-reproduced'
}
elseif ($threeResult.timedOut -and $singleResult.completed) {
    'same-process-third-snapshot-stall'
}
elseif ($threeResult.completed -and $singleResult.timedOut) {
    'shutdown-state-snapshot-stall'
}
elseif ($threeResult.timedOut -and $singleResult.timedOut) {
    'combined-or-shared-snapshot-stall'
}
else {
    'third-snapshot-shutdown-interaction-stall'
}

$reportPath = Join-Path $resolvedOutputRoot 'diagnostic-matrix.json'
[ordered]@{
    schemaVersion = 1
    sourceRevision = $sourceRevision
    playerPath = $resolvedPlayer
    playerSha256 = $playerSha256
    controllerPath = $controllerPath
    controllerSha256 = $controllerSha256
    buildReportPath = $resolvedBuildReport
    buildReportSha256 = $buildReportSha256
    snapshotTimeoutSeconds = $SnapshotTimeoutSeconds
    classification = $classification
    results = @($results)
} | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $reportPath -Encoding UTF8

Write-Output (
    "[FRAMEWORK_STAGE7_DIAGNOSTIC_MATRIX_READY] classification=$classification " +
    "report=$reportPath")

[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [string]$UnityCommand = 'unity',

    [ValidateRange(300, 14400)]
    [int]$TimeoutSeconds = 1800,

    [ValidateRange(0.001, 600000.0)]
    [double]$MaxJobsMedianMilliseconds = 250.0,

    [ValidateRange(0.001, 1000.0)]
    [double]$MaxJobsToManagedRatio = 12.0,

    [string]$OutputPath = 'Artifacts\Stage7\Editor\performance-evidence.json'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$projectVersionPath = Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt'
if (-not (Test-Path -LiteralPath $projectVersionPath -PathType Leaf)) {
    throw "项目路径无效，缺少 ProjectVersion.txt：$resolvedProject。"
}

$cliVersionText = (& $UnityCommand --version | Out-String).Trim()
if ($LASTEXITCODE -ne 0) {
    throw "无法执行 Unity CLI：$UnityCommand。"
}
if ($cliVersionText -ne '1.0.0-beta.5') {
    throw "要求 Unity CLI 1.0.0-beta.5，当前结果为：$cliVersionText。"
}

$logDirectory = Join-Path $resolvedProject 'Logs\Stage7'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$logPath = Join-Path $logDirectory 'benchmark-unity.log'
$reportPath = Join-Path $logDirectory 'benchmark-report.json'
$startedUtc = [DateTimeOffset]::UtcNow

$arguments = @(
    'run',
    $resolvedProject,
    '--timeout',
    $TimeoutSeconds.ToString([Globalization.CultureInfo]::InvariantCulture),
    '--non-interactive',
    '--format',
    'json',
    '--',
    '-disable-assembly-updater',
    '-executeMethod',
    'TGF.Game.Editor.Stage7.Stage7BenchmarkRunner.RunForCli',
    '-logFile',
    $logPath
)

& $UnityCommand @arguments
if ($LASTEXITCODE -ne 0) {
    throw "Unity 阶段7基准执行失败，退出码：$LASTEXITCODE；日志：$logPath。"
}
if (-not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
    throw "Unity 未生成阶段7基准日志：$logPath。"
}
if ((Get-Content -LiteralPath $logPath -Raw -Encoding UTF8) -notmatch
    '\[FRAMEWORK_STAGE7_BENCHMARK_READY\]') {
    throw "Unity 基准退出但缺少成功标记，请检查：$logPath。"
}
if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
    throw "Unity 未生成阶段7基准报告：$reportPath。"
}

$reportItem = Get-Item -LiteralPath $reportPath
if ($reportItem.LastWriteTimeUtc -lt $startedUtc.UtcDateTime.AddSeconds(-2)) {
    throw "阶段7基准报告未在本次运行中更新：$reportPath。"
}

$evidenceScript = Join-Path $PSScriptRoot 'New-Stage7PerformanceEvidence.ps1'
& $evidenceScript `
    -ProjectPath $resolvedProject `
    -BenchmarkReportPath $reportPath `
    -TargetPlatform Editor `
    -MaxJobsMedianMilliseconds $MaxJobsMedianMilliseconds `
    -MaxJobsToManagedRatio $MaxJobsToManagedRatio `
    -OutputPath $OutputPath
if ($LASTEXITCODE -ne 0) {
    throw "阶段7编辑器性能证据校验失败，退出码：$LASTEXITCODE。"
}

Write-Output "[FRAMEWORK_STAGE7_EDITOR_BENCHMARK_READY] report=$reportPath evidence=$OutputPath"

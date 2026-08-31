[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string]$OutputPath = '',
    [string]$UnityCommand = 'unity',
    [ValidateRange(300, 3600)]
    [int]$TimeoutSeconds = 1800
)

$ErrorActionPreference = 'Stop'
$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$logRoot = Join-Path $resolvedProject 'Logs\DOTween'
New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
$arguments = @(
    'run',
    $resolvedProject,
    '--timeout',
    $TimeoutSeconds.ToString(),
    '--non-interactive',
    '--format',
    'json',
    '--',
    '-nographics',
    '-executeMethod',
    'TGF.Game.Editor.Stage0.DotweenProProvisioner.CaptureConfiguredPackageForCli',
    '-logFile',
    (Join-Path $logRoot 'configured-capture.log')
)
if (-not [string]::IsNullOrWhiteSpace($OutputPath)) {
    $arguments += @('-tgfDotweenConfiguredPackageOutput', [IO.Path]::GetFullPath($OutputPath))
}

& $UnityCommand @arguments
if ($LASTEXITCODE -ne 0) {
    throw 'DOTween Pro 本机配置包捕获失败。'
}

Write-Output '[FRAMEWORK_DOTWEEN_CONFIGURED_CAPTURE_READY] 已捕获本机配置包。'

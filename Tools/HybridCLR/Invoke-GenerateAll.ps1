[CmdletBinding()]
param(
    [ValidateSet('Windows', 'Android', 'iOS', 'WebGL')]
    [string]$Target = 'Windows',
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string]$UnityCommand = 'unity',
    [string]$DOTweenProConfiguredPackagePath = '',
    [string]$LogPath = (Join-Path $ProjectPath "Logs\Stage3Validation\hybridclr-$Target.log")
)

$ErrorActionPreference = 'Stop'
$unityEvidenceSecurityModule = Join-Path `
    $PSScriptRoot `
    '..\Validation\UnityEvidenceSecurity.psm1'
Import-Module $unityEvidenceSecurityModule -Force
$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$provisionArguments = @(
    '-NoProfile',
    '-File',
    (Join-Path $resolvedProject 'Tools\DOTween\Invoke-DOTweenProProvisioning.ps1'),
    '-ProjectPath',
    $resolvedProject,
    '-UnityCommand',
    $UnityCommand
)
if (-not [string]::IsNullOrWhiteSpace($DOTweenProConfiguredPackagePath)) {
    $provisionArguments += @(
        '-ConfiguredPackagePath',
        [IO.Path]::GetFullPath($DOTweenProConfiguredPackagePath))
}
& pwsh @provisionArguments
if ($LASTEXITCODE -ne 0) {
    throw 'HybridCLR Generate All 的 DOTween Pro 自动供给失败。'
}

$methods = @{
    Windows = 'TGF.Game.Editor.Stage3.Stage3HybridClrGate.GenerateAllWindows'
    Android = 'TGF.Game.Editor.Stage3.Stage3HybridClrGate.GenerateAllAndroid'
    iOS = 'TGF.Game.Editor.Stage3.Stage3HybridClrGate.GenerateAllIos'
    WebGL = 'TGF.Game.Editor.Stage3.Stage3HybridClrGate.GenerateAllWebGl'
}

$logDirectory = Split-Path -Parent $LogPath
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
try {
    & $UnityCommand run $resolvedProject `
        --timeout 3600 `
        --non-interactive `
        --format json `
        -- `
        -nographics `
        -executeMethod $methods[$Target] `
        -logFile $LogPath
    if ($LASTEXITCODE -ne 0) {
        throw "HybridCLR Generate All 失败，退出码：$LASTEXITCODE，日志：$LogPath"
    }
}
finally {
    Protect-UnityEvidenceLog -Path $LogPath -AllowedRoot $logDirectory
}

if (-not (Select-String -LiteralPath $LogPath -SimpleMatch '[STAGE3_HYBRIDCLR_GENERATE_ALL_OK]' -Quiet)) {
    throw "HybridCLR 日志缺少成功标记：$LogPath"
}

Write-Output "[STAGE3_HYBRIDCLR_GENERATE_ALL_OK] target=$Target log=$LogPath"

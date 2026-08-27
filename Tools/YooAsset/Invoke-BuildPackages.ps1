[CmdletBinding()]
param(
    [ValidateSet('EditorSimulate', 'SBP')]
    [string]$Pipeline = 'EditorSimulate',
    [ValidateSet('Windows', 'Android', 'iOS', 'WebGL')]
    [string]$Target = 'Windows',
    [string]$PackageVersion = 'stage3-dev',
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string]$UnityCommand = 'unity',
    [string]$LogPath = (Join-Path $ProjectPath "Logs\Stage3Validation\yooasset-$Pipeline-$Target.log"),
    [switch]$IncludeSymbols
)

$ErrorActionPreference = 'Stop'
$method = if ($Pipeline -eq 'SBP') {
    'TGF.Game.Editor.Stage3.Stage3YooAssetBuildGate.BuildAllSbp'
} else {
    'TGF.Game.Editor.Stage3.Stage3YooAssetBuildGate.BuildAllEditorSimulate'
}
$marker = if ($Pipeline -eq 'SBP') {
    '[STAGE3_YOOASSET_SBP_OK]'
} else {
    '[STAGE3_YOOASSET_EDITOR_SIMULATE_OK]'
}

$logDirectory = Split-Path -Parent $LogPath
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
if ($Pipeline -ne 'SBP' -and $IncludeSymbols) {
    throw '-IncludeSymbols 只允许用于 SBP；EditorSimulate 固定包含开发符号。'
}

$unityArguments = @(
    'run',
    $ProjectPath,
    '--timeout',
    '3600',
    '--non-interactive',
    '--format',
    'json',
    '--',
    '-nographics',
    '-executeMethod',
    $method,
    '-stage3BuildTarget',
    $Target,
    '-stage3PackageVersion',
    $PackageVersion
)
if ($IncludeSymbols) {
    $unityArguments += @('-stage3IncludeSymbols', '1')
}
$unityArguments += @('-logFile', $LogPath)

& $UnityCommand @unityArguments
if ($LASTEXITCODE -ne 0) {
    throw "YooAsset 六包构建失败，退出码：$LASTEXITCODE，日志：$LogPath"
}

if (-not (Select-String -LiteralPath $LogPath -SimpleMatch $marker -Quiet)) {
    throw "YooAsset 日志缺少成功标记：$LogPath"
}

$symbols = if ($Pipeline -eq 'SBP') { [bool]$IncludeSymbols } else { $true }
Write-Output "$marker pipeline=$Pipeline target=$Target version=$PackageVersion symbols=$symbols log=$LogPath"

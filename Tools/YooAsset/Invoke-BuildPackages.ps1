[CmdletBinding()]
param(
    [ValidateSet('EditorSimulate', 'SBP')]
    [string]$Pipeline = 'EditorSimulate',
    [ValidateSet('Windows', 'Android', 'iOS', 'WebGL')]
    [string]$Target = 'Windows',
    [string]$PackageVersion = 'stage3-dev',
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string]$UnityCommand = 'unity',
    [string]$LogPath = (Join-Path $ProjectPath "Logs\Stage3Validation\yooasset-$Pipeline-$Target.log")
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
& $UnityCommand run $ProjectPath `
    --timeout 3600 `
    --non-interactive `
    --format json `
    -- `
    -nographics `
    -executeMethod $method `
    -stage3BuildTarget $Target `
    -stage3PackageVersion $PackageVersion `
    -logFile $LogPath
if ($LASTEXITCODE -ne 0) {
    throw "YooAsset 六包构建失败，退出码：$LASTEXITCODE，日志：$LogPath"
}

if (-not (Select-String -LiteralPath $LogPath -SimpleMatch $marker -Quiet)) {
    throw "YooAsset 日志缺少成功标记：$LogPath"
}

Write-Output "$marker pipeline=$Pipeline target=$Target version=$PackageVersion log=$LogPath"

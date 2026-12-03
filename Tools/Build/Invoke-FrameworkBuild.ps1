[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet(
        'development-windows',
        'development-windows-host',
        'release-windows',
        'development-android',
        'release-android',
        'release-ios',
        'webgl-minigame')]
    [string]$ProfileId,

    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [string]$OutputPath = '',

    [string]$DOTweenProConfiguredPackagePath = '',

    [ValidateLength(1, 128)]
    [ValidatePattern('^[A-Za-z0-9](?:[A-Za-z0-9._-]{0,126}[A-Za-z0-9])?\z')]
    [ValidateScript({
        $stem = ($_ -split '\.', 2)[0]
        if ($stem -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') {
            throw 'PackageVersion 不能使用 Windows 设备保留名。'
        }
        $true
    })]
    [string]$PackageVersion = 'local-dev',

    [switch]$UsePreparedContent,
    [switch]$ContentOnly,

    [ValidateRange(300, 14400)]
    [int]$TimeoutSeconds = 7200
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$unityEvidenceSecurityModule = Join-Path `
    $PSScriptRoot `
    '..\Validation\UnityEvidenceSecurity.psm1'
Import-Module $unityEvidenceSecurityModule -Force

function Invoke-CheckedProcess {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,

        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    & $FilePath @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "命令执行失败，退出码：$LASTEXITCODE。"
    }
}

function Invoke-UnityMethod {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Method,

        [Parameter(Mandatory = $true)]
        [string]$LogPath,

        [string[]]$ExtraArguments = @()
    )

    $arguments = @(
        'run',
        $resolvedProject,
        '--timeout',
        $TimeoutSeconds.ToString(),
        '--non-interactive',
        '--format',
        'json',
        '--',
        '-disable-assembly-updater',
        '-executeMethod',
        $Method,
        '-logFile',
        $LogPath
    ) + $ExtraArguments
    try {
        Invoke-CheckedProcess -FilePath 'unity' -Arguments $arguments
    }
    finally {
        Protect-UnityEvidenceLog `
            -Path $LogPath `
            -AllowedRoot ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($LogPath)))
    }
}

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$projectVersionPath = Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt'
if (-not (Test-Path -LiteralPath $projectVersionPath -PathType Leaf)) {
    throw "项目路径无效，缺少 ProjectVersion.txt：$resolvedProject。"
}

$cliVersion = (& unity --version).Trim()
if ($LASTEXITCODE -ne 0 -or $cliVersion -cnotin @('1.0.0-beta.6', '1.2.0')) {
    throw "要求 Unity CLI 1.0.0-beta.6 或 1.2.0，当前结果为：$cliVersion。"
}

if ($ContentOnly -and ($ProfileId -ne 'development-windows-host' -or $UsePreparedContent)) {
    throw '-ContentOnly 仅用于重新生成 Windows 开发 Host 候选内容。'
}
if ($ProfileId -eq 'development-windows-host' -and !$UsePreparedContent) {
    $endpoints = @(
        @{ Value=$env:TGF_RESOURCE_PRIMARY_URL; Schemes=@('http','https') }
        @{ Value=$env:TGF_SERVER_ENDPOINT; Schemes=@('ws','wss') }
    )
    if ($env:TGF_RESOURCE_FALLBACK_URL) {
        $endpoints += @{ Value=$env:TGF_RESOURCE_FALLBACK_URL; Schemes=@('http','https') }
    }
    foreach ($entry in $endpoints) {
        $uri = $null
        if (![Uri]::TryCreate($entry.Value, [UriKind]::Absolute, [ref]$uri) -or
            !$uri.IsLoopback -or $uri.Scheme -notin $entry.Schemes -or
            $uri.UserInfo -or $uri.Query -or $uri.Fragment) {
            throw 'Windows 开发 Host 必须配置回环 http/https 资源根与回环 ws/wss 服务端点。'
        }
    }
}

$defaultOutputs = @{
    'development-windows' = 'Builds\Development\Windows\TGFFramework.exe'
    'development-windows-host' = 'Builds\Development\WindowsHost\TGFFramework.exe'
    'release-windows' = 'Builds\Release\Windows\TGFFramework.exe'
    'development-android' = 'Builds\Development\Android\TGFFramework.apk'
    'release-android' = 'Builds\Release\Android\TGFFramework.aab'
    'release-ios' = 'Builds\Release\iOS'
    'webgl-minigame' = 'Builds\Release\WebGL'
}

$profileTargets = @{
    'development-windows' = 'Windows'
    'development-windows-host' = 'Windows'
    'release-windows' = 'Windows'
    'development-android' = 'Android'
    'release-android' = 'Android'
    'release-ios' = 'iOS'
    'webgl-minigame' = 'WebGL'
}
$target = $profileTargets[$ProfileId]

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $resolvedProject $defaultOutputs[$ProfileId]
}
elseif (-not [System.IO.Path]::IsPathRooted($OutputPath)) {
    $OutputPath = Join-Path $resolvedProject $OutputPath
}

$resolvedOutput = [System.IO.Path]::GetFullPath($OutputPath)
$projectAssetsRoot = [System.IO.Path]::GetFullPath((Join-Path $resolvedProject 'Assets'))
$projectBuildsRoot = [System.IO.Path]::GetFullPath((Join-Path $resolvedProject 'Builds'))
if ($resolvedOutput -eq $resolvedProject `
    -or $resolvedOutput.StartsWith(
        $projectAssetsRoot + [System.IO.Path]::DirectorySeparatorChar,
        [System.StringComparison]::OrdinalIgnoreCase)) {
    throw '构建输出不得指向项目根目录或 Assets 目录。'
}
if (-not $resolvedOutput.StartsWith(
        $projectBuildsRoot + [System.IO.Path]::DirectorySeparatorChar,
        [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "为保证确定性清理，Player 输出必须位于项目 Builds 子目录：$projectBuildsRoot。"
}

$playerOutputRoot = if ([System.IO.Path]::HasExtension($resolvedOutput)) {
    [System.IO.Path]::GetDirectoryName($resolvedOutput)
}
else {
    $resolvedOutput
}
$playerOutputRoot = [System.IO.Path]::GetFullPath($playerOutputRoot)
if ($playerOutputRoot -eq $projectBuildsRoot `
    -or -not $playerOutputRoot.StartsWith(
        $projectBuildsRoot + [System.IO.Path]::DirectorySeparatorChar,
        [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "拒绝清理非独立 Profile 输出目录：$playerOutputRoot。"
}

$logDirectory = Join-Path $resolvedProject 'Logs\Build'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$logPath = Join-Path $logDirectory "$ProfileId.log"

if ([string]::IsNullOrWhiteSpace($env:TGF_RESOURCE_VERSION)) {
    $env:TGF_RESOURCE_VERSION = $PackageVersion
}
if ([string]::IsNullOrWhiteSpace($env:TGF_CODE_VERSION)) {
    $env:TGF_CODE_VERSION = $PackageVersion
}
if ($env:TGF_RESOURCE_VERSION -cne $PackageVersion `
    -or $env:TGF_CODE_VERSION -cne $PackageVersion) {
    throw 'TGF_RESOURCE_VERSION、TGF_CODE_VERSION 与 PackageVersion 必须完全一致。'
}
$revision = (& git -C $resolvedProject rev-parse HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $revision -notmatch '^[0-9a-f]{40}$') {
    throw '无法取得当前 Git HEAD，构建版本身份不完整。'
}
if ([string]::IsNullOrWhiteSpace($env:TGF_SOURCE_REVISION)) {
    $env:TGF_SOURCE_REVISION = $revision
}
elseif ($env:TGF_SOURCE_REVISION -cne $revision) {
    throw "TGF_SOURCE_REVISION 必须等于当前 Git HEAD：$revision。"
}
if ([string]::IsNullOrWhiteSpace($env:TGF_BUILD_NUMBER)) {
    $env:TGF_BUILD_NUMBER = "local-$([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())"
}
if ($env:TGF_BUILD_NUMBER.Length -gt 128 `
    -or $env:TGF_BUILD_NUMBER -notmatch '^[A-Za-z0-9._-]+$') {
    throw 'TGF_BUILD_NUMBER 只能包含字母、数字、点、下划线和连字符，且长度不得超过 128。'
}

$hybridLog = Join-Path $logDirectory "hybridclr-$target.log"
$manifestLog = Join-Path $logDirectory "manifest-$ProfileId.log"
$yooAssetLog = Join-Path $logDirectory "yooasset-$target.log"
$compatibilityLog = Join-Path $logDirectory "compatibility-$ProfileId.log"
$buildReportPath = Join-Path $resolvedProject "Artifacts\BuildReports\$ProfileId.json"

if (!$ContentOnly) {
    foreach ($generatedEvidencePath in @($logPath, $buildReportPath)) {
        if (Test-Path -LiteralPath $generatedEvidencePath -PathType Leaf) {
            Remove-Item -LiteralPath $generatedEvidencePath -Force
        }
    }
}
$buildStartedAtUtc = [DateTime]::UtcNow

Push-Location $resolvedProject
try {
    if (-not $UsePreparedContent) {
        $generateAllArguments = @(
            '-NoProfile',
            '-File',
            (Join-Path $resolvedProject 'Tools\HybridCLR\Invoke-GenerateAll.ps1'),
            '-Target',
            $target,
            '-ProjectPath',
            $resolvedProject,
            '-LogPath',
            $hybridLog
        )
        if (-not [string]::IsNullOrWhiteSpace($DOTweenProConfiguredPackagePath)) {
            $generateAllArguments += @(
                '-DOTweenProConfiguredPackagePath',
                [IO.Path]::GetFullPath($DOTweenProConfiguredPackagePath))
        }
        try {
            Invoke-CheckedProcess -FilePath 'pwsh' -Arguments $generateAllArguments
        }
        finally {
            Protect-UnityEvidenceLog -Path $hybridLog -AllowedRoot $logDirectory
        }

        Invoke-UnityMethod `
            -Method 'TGF.Game.Editor.Build.FrameworkBuildManifestGenerator.GenerateForCli' `
            -LogPath $manifestLog `
            -ExtraArguments @('-tgfBuildProfile', $ProfileId)

        $yooAssetArguments = @(
            '-NoProfile',
            '-File',
            (Join-Path $resolvedProject 'Tools\YooAsset\Invoke-BuildPackages.ps1'),
            '-Pipeline',
            'SBP',
            '-Target',
            $target,
            '-PackageVersion',
            $PackageVersion,
            '-ProjectPath',
            $resolvedProject,
            '-LogPath',
            $yooAssetLog
        )
        if ($ProfileId -in @('development-windows', 'development-windows-host', 'development-android')) {
            $yooAssetArguments += '-IncludeSymbols'
        }
        try {
            Invoke-CheckedProcess -FilePath 'pwsh' -Arguments $yooAssetArguments
        }
        finally {
            Protect-UnityEvidenceLog -Path $yooAssetLog -AllowedRoot $logDirectory
        }
    }

    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Build.FrameworkReleaseCompatibilityValidator.ValidateForCli' `
        -LogPath $compatibilityLog `
        -ExtraArguments @(
            '-tgfBuildProfile',
            $ProfileId,
            '-stage3PackageVersion',
            $PackageVersion
        )

    if ($ProfileId -eq 'development-windows-host') {
        $hostRoot = Join-Path $resolvedProject "Artifacts/DevelopmentHost/$PackageVersion"
        $hostReport = Join-Path $resolvedProject "Artifacts/BuildReports/$ProfileId/$PackageVersion.json"
        if (!(Test-Path -LiteralPath $hostRoot -PathType Container) -or
            !(Test-Path -LiteralPath $hostReport -PathType Leaf) -or
            (Get-Item -LiteralPath $hostReport).LastWriteTimeUtc -lt $buildStartedAtUtc.AddSeconds(-2) -or
            !(Select-String -LiteralPath $compatibilityLog -SimpleMatch '[FRAMEWORK_RELEASE_COMPATIBILITY_READY]' -Quiet)) {
            throw '开发 Host 未生成本轮通过相容性校验的六包内容。'
        }
        if ($ContentOnly) {
            Write-Output "[FRAMEWORK_HOST_CONTENT_READY] profile=$ProfileId version=$PackageVersion root=$hostRoot"
            return
        }
    }

    if (Test-Path -LiteralPath $playerOutputRoot) {
        $verifiedOutputRoot = [System.IO.Path]::GetFullPath($playerOutputRoot)
        if (-not $verifiedOutputRoot.StartsWith(
                $projectBuildsRoot + [System.IO.Path]::DirectorySeparatorChar,
                [System.StringComparison]::OrdinalIgnoreCase)) {
            throw "Player 输出目录越出 Builds，拒绝清理：$verifiedOutputRoot。"
        }

        Remove-Item -LiteralPath $verifiedOutputRoot -Recurse -Force
    }

    $unityArguments = @(
        'run',
        $resolvedProject,
        '--timeout',
        $TimeoutSeconds.ToString(),
        '--non-interactive',
        '--format',
        'json',
        '--',
        '-disable-assembly-updater',
        '-executeMethod',
        'TGF.Game.Editor.Build.FrameworkBuildCommand.BuildFromCli',
        '-tgfBuildProfile',
        $ProfileId,
        '-stage3PackageVersion',
        $PackageVersion,
        '-tgfBuildOutput',
        $resolvedOutput,
        '-logFile',
        $logPath
    )

    try {
        Invoke-CheckedProcess -FilePath 'unity' -Arguments $unityArguments
    }
    finally {
        Protect-UnityEvidenceLog -Path $logPath -AllowedRoot $logDirectory
    }
}
finally {
    Pop-Location
}
if (-not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
    throw "Unity 未生成构建日志：$logPath。"
}

$logText = Get-Content -LiteralPath $logPath -Raw
if ($logText -notmatch '\[FRAMEWORK_PLAYER_BUILD_SUCCEEDED\]') {
    throw "构建命令退出但缺少成功标记，请检查：$logPath。"
}
if (-not (Test-Path -LiteralPath $buildReportPath -PathType Leaf)) {
    throw "Unity 未生成本轮构建报告：$buildReportPath。"
}
$reportInfo = Get-Item -LiteralPath $buildReportPath
if ($reportInfo.LastWriteTimeUtc -lt $buildStartedAtUtc.AddSeconds(-2)) {
    throw "构建报告不是本轮生成：$buildReportPath。"
}
$buildReport = Get-Content -LiteralPath $buildReportPath -Raw | ConvertFrom-Json
if ($buildReport.profileId -cne $ProfileId `
    -or $buildReport.result -cne 'Succeeded' `
    -or [System.IO.Path]::GetFullPath([string]$buildReport.outputPath) -cne $resolvedOutput) {
    throw "构建报告身份、结果或输出路径不匹配：$buildReportPath。"
}
if (-not (Test-Path -LiteralPath $resolvedOutput)) {
    throw "构建报告成功但输出不存在：$resolvedOutput。"
}

Write-Output "[FRAMEWORK_BUILD_SCRIPT_READY] profile=$ProfileId target=$target version=$PackageVersion output=$resolvedOutput"

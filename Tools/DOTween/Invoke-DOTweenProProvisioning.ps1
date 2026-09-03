[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string]$ConfiguredPackagePath = '',
    [string]$UnityCommand = 'unity',
    [ValidateRange(300, 3600)]
    [int]$TimeoutSeconds = 1800
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$unityEvidenceSecurityModule = Join-Path `
    $PSScriptRoot `
    '..\Validation\UnityEvidenceSecurity.psm1'
Import-Module $unityEvidenceSecurityModule -Force

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$projectVersionPath = Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt'
if (-not (Test-Path -LiteralPath $projectVersionPath -PathType Leaf)) {
    throw "DOTween Pro 自动供给项目路径无效：$resolvedProject。"
}

function Get-DefaultConfiguredPackagePath {
    $local = [Environment]::GetFolderPath([Environment+SpecialFolder]::LocalApplicationData)
    return Join-Path `
        $local `
        'TGF.Game.Framework\LicensedAssets\DOTweenPro\1.0.430\DOTweenPro-1.0.430-Unity-6000.5.10f1-configured.unitypackage'
}

function Resolve-ConfiguredPackagePath {
    if (-not [string]::IsNullOrWhiteSpace($ConfiguredPackagePath)) {
        return [IO.Path]::GetFullPath($ConfiguredPackagePath)
    }

    if (-not [string]::IsNullOrWhiteSpace($env:TGF_DOTWEEN_PRO_CONFIGURED_PACKAGE)) {
        return [IO.Path]::GetFullPath($env:TGF_DOTWEEN_PRO_CONFIGURED_PACKAGE)
    }

    return Get-DefaultConfiguredPackagePath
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
        '-nographics',
        '-executeMethod',
        $Method,
        '-logFile',
        $LogPath
    ) + $ExtraArguments
    try {
        & $UnityCommand @arguments
        if ($LASTEXITCODE -ne 0) {
            throw "DOTween Pro Unity 步骤失败：$Method；日志：$LogPath。"
        }
    }
    finally {
        Protect-UnityEvidenceLog `
            -Path $LogPath `
            -AllowedRoot ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($LogPath)))
    }
}

function Invoke-UnityPackageImport {
    param(
        [Parameter(Mandatory = $true)]
        [string]$PackagePath,
        [Parameter(Mandatory = $true)]
        [string]$LogPath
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
        '-nographics',
        '-importPackage',
        $PackagePath,
        '-logFile',
        $LogPath
    )
    try {
        & $UnityCommand @arguments
        if ($LASTEXITCODE -ne 0) {
            throw "DOTween Pro 本机配置包导入失败；日志：$LogPath。"
        }
    }
    finally {
        Protect-UnityEvidenceLog `
            -Path $LogPath `
            -AllowedRoot ([IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($LogPath)))
    }
}

$packagePath = Resolve-ConfiguredPackagePath
$projectRootPrefix = $resolvedProject.TrimEnd(
    [IO.Path]::DirectorySeparatorChar,
    [IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
if ($packagePath.StartsWith(
        $projectRootPrefix,
        [StringComparison]::OrdinalIgnoreCase) `
    -or [IO.Path]::GetExtension($packagePath) -cne '.unitypackage') {
    throw 'DOTween Pro 本机配置包必须位于项目外且扩展名为 .unitypackage。'
}
$receiptPath = $packagePath + '.receipt.json'
if (-not (Test-Path -LiteralPath $packagePath -PathType Leaf) `
    -or -not (Test-Path -LiteralPath $receiptPath -PathType Leaf)) {
    throw (
        "缺少已由官方 Utility Panel 完成 Setup 的 DOTween Pro 本机配置包或回执：" +
        "$packagePath。每台合法开发机只需执行一次 Setup 与捕获。")
}

$receipt = Get-Content -LiteralPath $receiptPath -Raw -Encoding UTF8 |
    ConvertFrom-Json -Depth 8
$actualPackage = Get-Item -LiteralPath $packagePath
$actualSha256 = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).
    Hash.ToLowerInvariant()
if ([string]$receipt.schemaVersion -cne '1' `
    -or [string]$receipt.unityVersion -cne '6000.5.10f1' `
    -or [string]$receipt.coreVersion -cne '1.3.030' `
    -or [string]$receipt.proVersion -cne '1.0.430' `
    -or [long]$receipt.sourcePackageLength -ne 603344 `
    -or [string]$receipt.sourcePackageSha256 -cne
        '2244448acb4b8cbb2ef97794d1c22d7e4225e1a506fec79c357dafcda6d4882f' `
    -or [long]$receipt.configuredPackageLength -ne $actualPackage.Length `
    -or [string]$receipt.configuredPackageSha256 -cne $actualSha256 `
    -or [string]$receipt.setupMethod -cne 'official-dotween-utility-panel') {
    throw "DOTween Pro 本机配置包回执或字节身份不匹配：$receiptPath。"
}

$logRoot = Join-Path $resolvedProject 'Logs\DOTween'
New-Item -ItemType Directory -Path $logRoot -Force | Out-Null
$vendorRoot = Join-Path $resolvedProject 'Assets\Plugins\Demigiant'
$coreDll = Join-Path $resolvedProject 'Assets\Plugins\Demigiant\DOTween\DOTween.dll'
$proDll = Join-Path $resolvedProject 'Assets\Plugins\Demigiant\DOTweenPro\DOTweenPro.dll'
$settings = Join-Path $resolvedProject 'Assets\Resources\DOTweenSettings.asset'
$upgradeManager = Join-Path `
    $resolvedProject `
    'Assets\Plugins\Demigiant\DOTween\Editor\DOTweenUpgradeManager.dll'
$corePresent = Test-Path -LiteralPath $coreDll -PathType Leaf
$proPresent = Test-Path -LiteralPath $proDll -PathType Leaf

if ($corePresent -ne $proPresent `
    -or ((Test-Path -LiteralPath $vendorRoot -PathType Container) `
        -and -not ($corePresent -and $proPresent)) `
    -or ((Test-Path -LiteralPath $settings -PathType Leaf) `
        -and -not ($corePresent -and $proPresent))) {
    throw '现有 DOTween Pro 是不完整或混合安装，拒绝自动覆盖。'
}

if (-not $corePresent) {
    $projectSettingsPath = Join-Path $resolvedProject 'ProjectSettings\ProjectSettings.asset'
    if (-not (Test-Path -LiteralPath $projectSettingsPath -PathType Leaf)) {
        throw "DOTween Pro 自动供给缺少 ProjectSettings.asset：$projectSettingsPath。"
    }

    $projectSettingsBytes = [IO.File]::ReadAllBytes($projectSettingsPath)
    try {
        Invoke-UnityPackageImport `
            -PackagePath $packagePath `
            -LogPath (Join-Path $logRoot 'configured-import.log')
    }
    finally {
        [IO.File]::WriteAllBytes($projectSettingsPath, $projectSettingsBytes)
    }

    if (-not (Test-Path -LiteralPath $coreDll -PathType Leaf) `
        -or -not (Test-Path -LiteralPath $proDll -PathType Leaf) `
        -or -not (Test-Path -LiteralPath $settings -PathType Leaf) `
        -or (Test-Path -LiteralPath $upgradeManager -PathType Leaf)) {
        throw 'DOTween Pro 本机配置包导入结果不完整或不是已 Setup 状态。'
    }
}
elseif (-not (Test-Path -LiteralPath $settings -PathType Leaf) `
    -or (Test-Path -LiteralPath $upgradeManager -PathType Leaf)) {
    throw '现有 DOTween Pro 是未完成 Setup 或混合安装，拒绝以配置包静默覆盖。'
}

$generatedSource = Join-Path `
    $resolvedProject `
    'Assets\TGFLocalLicensed\DOTween\DotweenPresentationTweenService.Generated.cs'
$template = Join-Path `
    $resolvedProject `
    'Tools\DOTween\Adapter\DotweenPresentationTweenService.Generated.cs.txt'
$compilerResponse = Join-Path $resolvedProject 'Assets\csc.rsp'
$assemblyReference = Join-Path `
    $resolvedProject `
    'Assets\TGFLocalLicensed\DOTween\TGF.Game.Presentation.AOT.asmref'
$activationReceipt = Join-Path `
    $resolvedProject `
    'Assets\TGFLocalLicensed\DOTween\activation.json'
$expectedCompilerResponse = "-define:TGF_DOTWEEN_LICENSED_VALIDATED`n"
$expectedAssemblyReference =
    '{"reference":"GUID:3169e8391f21e2e498845982d5ac505f"}' + "`n"
$activationRequired = -not (Test-Path -LiteralPath $generatedSource -PathType Leaf)
if (-not $activationRequired) {
    $activationRequired = (Get-FileHash -LiteralPath $generatedSource -Algorithm SHA256).Hash -cne
        (Get-FileHash -LiteralPath $template -Algorithm SHA256).Hash
}
if (-not $activationRequired) {
    $activationRequired = (
        -not (Test-Path -LiteralPath $compilerResponse -PathType Leaf) -or
        [IO.File]::ReadAllText($compilerResponse) -cne $expectedCompilerResponse)
}
if (-not $activationRequired) {
    $activationRequired = (
        -not (Test-Path -LiteralPath $assemblyReference -PathType Leaf) -or
        [IO.File]::ReadAllText($assemblyReference) -cne $expectedAssemblyReference)
}
if (-not $activationRequired) {
    if (-not (Test-Path -LiteralPath $activationReceipt -PathType Leaf)) {
        $activationRequired = $true
    }
    else {
        try {
            $localReceipt = Get-Content -LiteralPath $activationReceipt -Raw -Encoding UTF8 |
                ConvertFrom-Json -Depth 8
            $activationRequired = (
                [string]$localReceipt.schemaVersion -cne '2' -or
                [string]$localReceipt.configuredPackageSha256 -cne $actualSha256)
        }
        catch {
            $activationRequired = $true
        }
    }
}

if ($activationRequired) {
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Stage0.DotweenProProvisioner.ActivateConfiguredForCli' `
        -LogPath (Join-Path $logRoot 'aot-activation.log') `
        -ExtraArguments @('-tgfDotweenConfiguredSha256', $actualSha256)
}

Invoke-UnityMethod `
    -Method 'TGF.Game.Editor.Stage0.DotweenProProvisioner.ValidateConfiguredForCli' `
    -LogPath (Join-Path $logRoot 'aot-validation.log') `
    -ExtraArguments @('-tgfDotweenConfiguredSha256', $actualSha256)

$validationLog = Join-Path $logRoot 'aot-validation.log'
if (-not (Select-String `
        -LiteralPath $validationLog `
        -SimpleMatch '[FRAMEWORK_DOTWEEN_AOT_VALIDATED]' `
        -Quiet)) {
    throw "DOTween Pro AOT 验证日志缺少成功标记：$validationLog。"
}

Write-Output (
    "[FRAMEWORK_DOTWEEN_PROVISIONING_READY] " +
    "core=1.3.030 pro=1.0.430 package=$packagePath")

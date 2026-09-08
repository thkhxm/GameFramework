[CmdletBinding()]
param(
    [string]$PackageRoot = (Split-Path -Parent $PSScriptRoot)
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Read-RequiredText {
    param([string]$RelativePath)

    $path = Join-Path $PackageRoot $RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "Google Mobile Ads 包缺少文件：$RelativePath。"
    }

    return [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
}

$assembly = Read-RequiredText `
    'Runtime/TGF.Game.SDK.Advertisements.GoogleMobileAds.AOT.asmdef' |
    ConvertFrom-Json
$platforms = @($assembly.includePlatforms | Sort-Object)
if ([string]::Join(',', $platforms) -cne 'Android,Editor,iOS') {
    throw 'Google Mobile Ads 适配程序集平台集合不正确。'
}

$adapter = Read-RequiredText 'Runtime/GoogleMobileAdsAdvertisementAdapter.cs'
foreach ($marker in @(
        'await GoogleMobileAdsInitializationGate.EnsureInitializedAsync',
        'loadActivationGeneration',
        'activationPolicy.ActivationChanged += OnActivationChanged',
        'Interlocked.Increment(ref activationGeneration)',
        'ServiceShutdownToken',
        'CancelBeforeCommitOrForShutdown')) {
    if (-not $adapter.Contains($marker, [StringComparison]::Ordinal)) {
        throw "Google Mobile Ads 延迟激活或撤回门禁缺少：$marker。"
    }
}

if ($adapter -match 'ca-app-pub-[0-9]{8,}') {
    throw 'Google Mobile Ads 包不得内置广告 App ID 或广告单元 ID。'
}

Write-Output '[GOOGLE_MOBILE_ADS_PACKAGE_READY] 延迟初始化、撤回代际与关闭收口门禁通过。'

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
        throw "Firebase Analytics 包缺少文件：$RelativePath。"
    }

    return [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8)
}

$androidManifest = [xml](Read-RequiredText `
    'Plugins/Android/TGFFirebasePrivacy.androidlib/AndroidManifest.xml')
$androidNamespace = 'http://schemas.android.com/apk/res/android'
$privacyEntries = @($androidManifest.manifest.application.'meta-data' | Where-Object {
    $_.GetAttribute('name', $androidNamespace) -ceq
        'firebase_analytics_collection_enabled'
})
if ($privacyEntries.Count -ne 1 `
    -or $privacyEntries[0].GetAttribute('value', $androidNamespace) -cne 'false') {
    throw 'Firebase Android 原生自动采集必须唯一且默认为关闭。'
}

$iosPostprocessor = Read-RequiredText 'Editor/FirebaseAnalyticsIosPostprocessor.cs'
foreach ($marker in @(
        'callbackOrder => 1200',
        'FIREBASE_ANALYTICS_COLLECTION_ENABLED',
        'SetBoolean(CollectionEnabledKey, false)',
        'value.AsBoolean()')) {
    if (-not $iosPostprocessor.Contains($marker, [StringComparison]::Ordinal)) {
        throw "Firebase iOS 原生自动采集门禁缺少：$marker。"
    }
}

$adapter = Read-RequiredText 'Runtime/FirebaseAnalyticsSinkAdapter.cs'
foreach ($marker in @(
        'activationPolicy.ActivationChanged += OnActivationChanged',
        'await EnsureActivatedAsync(operation.Token)',
        'SetAnalyticsCollectionEnabled(false)',
        'SetAnalyticsCollectionEnabled(true)')) {
    if (-not $adapter.Contains($marker, [StringComparison]::Ordinal)) {
        throw "Firebase 运行时许可门禁缺少：$marker。"
    }
}

Write-Output '[FIREBASE_ANALYTICS_PACKAGE_READY] 原生默认关闭、延迟激活与撤回许可门禁通过。'

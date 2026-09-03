[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'

function Read-RequiredJson
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Label
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf))
    {
        throw "SDK 默认库存门禁缺少 $Label：$Path"
    }

    try
    {
        return Get-Content -LiteralPath $Path -Raw -Encoding UTF8 |
            ConvertFrom-Json -AsHashtable -Depth 64
    }
    catch
    {
        throw "SDK 默认库存门禁无法读取 $Label：$Path"
    }
}

function Assert-Condition
{
    param(
        [Parameter(Mandatory = $true)]
        [bool]$Condition,

        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    if (-not $Condition)
    {
        throw $Message
    }
}

function Get-Sha256Hex
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

$projectRoot = [System.IO.Path]::GetFullPath($ProjectPath)
$manifestPath = Join-Path $projectRoot 'Packages\manifest.json'
$packagesLockPath = Join-Path $projectRoot 'Packages\packages-lock.json'
$catalogPath = Join-Path $projectRoot 'ThirdPartySdk\catalog\sdk-catalog.json'
$selectionPath = Join-Path $projectRoot 'ThirdPartySdk\selections\sdk-none.json'
$sdkLockPath = Join-Path $projectRoot 'ThirdPartySdk\locks\sdk-none.sdk-lock.json'
$compositionPath = Join-Path $projectRoot 'Assets\Game\AOT\Infrastructure\ThirdPartySdk\Composition\SdkComposition.Generated.cs'

$manifest = Read-RequiredJson -Path $manifestPath -Label 'Packages manifest'
$packagesLock = Read-RequiredJson -Path $packagesLockPath -Label 'Packages lock'
$catalog = Read-RequiredJson -Path $catalogPath -Label 'SDK catalog'
$selection = Read-RequiredJson -Path $selectionPath -Label 'sdk-none selection'
$sdkLock = Read-RequiredJson -Path $sdkLockPath -Label 'sdk-none lock'

Assert-Condition -Condition ($manifest.ContainsKey('dependencies') -and
    $manifest.dependencies -is [System.Collections.IDictionary]) -Message 'manifest 缺少 dependencies 对象。'
Assert-Condition -Condition ($packagesLock.ContainsKey('dependencies') -and
    $packagesLock.dependencies -is [System.Collections.IDictionary]) -Message 'packages-lock 缺少 dependencies 对象。'
Assert-Condition -Condition ($selection.selectionId -ceq 'sdk-none') -Message '默认 selection 必须为 sdk-none。'
Assert-Condition -Condition ($selection.target -ceq 'any') -Message 'sdk-none target 必须为 any。'
Assert-Condition -Condition (@($selection.selectedNodes).Count -eq 0) -Message 'sdk-none 不得选择 provider 节点。'
Assert-Condition -Condition ($selection.configRefs -is [System.Collections.IDictionary] -and
    $selection.configRefs.Count -eq 0) -Message 'sdk-none 不得携带 provider 配置引用。'

Assert-Condition -Condition ($sdkLock.selectionId -ceq 'sdk-none') -Message 'sdk-none lock 的 selectionId 不匹配。'
Assert-Condition -Condition ($sdkLock.selectionSha256 -ceq (Get-Sha256Hex -Path $selectionPath)) -Message 'sdk-none lock 的 selection 摘要漂移。'
Assert-Condition -Condition ($sdkLock.catalogSha256 -ceq (Get-Sha256Hex -Path $catalogPath)) -Message 'sdk-none lock 的 catalog 摘要漂移。'
foreach ($emptyCollection in @('artifacts', 'composition', 'manifestDependencies', 'nodes'))
{
    Assert-Condition -Condition (@($sdkLock[$emptyCollection]).Count -eq 0) -Message "sdk-none lock 的 $emptyCollection 必须为空。"
}

$managedPackageIds = [System.Collections.Generic.HashSet[string]]::new(
    [System.StringComparer]::Ordinal)
foreach ($node in @($catalog.nodes))
{
    if ($null -ne $node.manifestDependency)
    {
        [void]$managedPackageIds.Add([string]$node.manifestDependency.packageId)
    }
}

Assert-Condition -Condition ($managedPackageIds.Count -gt 0) -Message 'SDK catalog 未声明受控 vendor 包，无法执行默认库存审计。'
foreach ($packageId in $managedPackageIds)
{
    Assert-Condition -Condition (-not $manifest.dependencies.ContainsKey($packageId)) -Message "sdk-none manifest 残留 vendor 包：$packageId"
    Assert-Condition -Condition (-not $packagesLock.dependencies.ContainsKey($packageId)) -Message "sdk-none packages-lock 残留 vendor 包：$packageId"
}

if (-not (Test-Path -LiteralPath $compositionPath -PathType Leaf))
{
    throw "SDK 默认库存门禁缺少 sdk-none Composition：$compositionPath"
}

$compositionText = Get-Content -LiteralPath $compositionPath -Raw -Encoding UTF8
Assert-Condition -Condition ($compositionText.Contains('public const string SelectionId = "sdk-none";')) -Message '默认 Composition 未声明 sdk-none。'
Assert-Condition -Condition ($compositionText.Contains($sdkLock.sdkGraphSha256)) -Message '默认 Composition 未绑定 sdk-none 图摘要。'
foreach ($disabledService in @(
    'new DisabledAuthenticationService()',
    'new DisabledAdvertisementService()',
    'new DisabledAnalyticsService()'))
{
    Assert-Condition -Condition ($compositionText.Contains($disabledService)) -Message "默认 Composition 未构造 $disabledService。"
}

Write-Output '[TGF_SDK_DEFAULT_INVENTORY_READY] sdk-none selection、lock、manifest、packages-lock 与 Composition 默认库存验证通过。'

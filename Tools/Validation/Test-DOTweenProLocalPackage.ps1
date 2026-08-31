[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [Parameter(Mandatory = $true)]
    [string]$UnityPackagePath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$contractPath = Join-Path $PSScriptRoot 'DOTweenProLocalPackage.lock.json'
if (-not (Test-Path -LiteralPath $contractPath -PathType Leaf)) {
    throw "DOTween Pro 本机锁定清单不存在：$contractPath。"
}

$contract = Get-Content -LiteralPath $contractPath -Raw -Encoding UTF8 |
    ConvertFrom-Json -Depth 8
$resolvedPackage = (Resolve-Path -LiteralPath $UnityPackagePath).Path
$packageFile = Get-Item -LiteralPath $resolvedPackage
$packageSha256 = (Get-FileHash -LiteralPath $resolvedPackage -Algorithm SHA256).
    Hash.ToLowerInvariant()
if ($packageFile.Length -ne [long]$contract.packageLength -or
    $packageSha256 -cne [string]$contract.packageSha256) {
    throw (
        "DOTween Pro 原始 unitypackage 身份不匹配：" +
        "length=$($packageFile.Length)/$($contract.packageLength) " +
        "sha256=$packageSha256/$($contract.packageSha256)。")
}

$installRoot = Join-Path $resolvedProject ([string]$contract.installRoot)
if (-not (Test-Path -LiteralPath $installRoot -PathType Container)) {
    throw "DOTween Pro 本机目录不存在：$installRoot。"
}
$resolvedInstallRoot = [System.IO.Path]::GetFullPath($installRoot).
    TrimEnd(
        [System.IO.Path]::DirectorySeparatorChar,
        [System.IO.Path]::AltDirectorySeparatorChar)
$installRootPrefix = $resolvedInstallRoot + [System.IO.Path]::DirectorySeparatorChar

$installRootMeta = $resolvedInstallRoot + '.meta'
if (-not (Test-Path -LiteralPath $installRootMeta -PathType Leaf)) {
    throw "DOTween Pro 本机根目录缺少 Unity 元数据：$installRootMeta。"
}
$rootMetaFile = Get-Item -LiteralPath $installRootMeta
$rootMetaSha256 = (Get-FileHash -LiteralPath $installRootMeta -Algorithm SHA256).
    Hash.ToLowerInvariant()
if ($rootMetaFile.Length -ne [long]$contract.installRootMeta.length -or
    $rootMetaSha256 -cne [string]$contract.installRootMeta.sha256) {
    throw 'DOTween Pro 本机根目录 Unity 元数据身份不匹配。'
}

$expectedFiles = @{}
foreach ($record in @($contract.installedFiles)) {
    $relativePath = [string]$record.path
    $normalizedRelativePath = $relativePath.Replace([char]'\', [char]'/')
    if ([string]::IsNullOrWhiteSpace($relativePath) -or
        [System.IO.Path]::IsPathRooted($relativePath) -or
        $relativePath.IndexOf([char]'\') -ge 0 -or
        $normalizedRelativePath -match '(^|/)\.\.(/|$)' -or
        $expectedFiles.ContainsKey($normalizedRelativePath)) {
        throw "DOTween Pro 锁定清单包含无效或重复路径：$relativePath。"
    }

    $nativeRelativePath = $normalizedRelativePath.Replace(
        '/',
        [System.IO.Path]::DirectorySeparatorChar)
    $resolvedPath = [System.IO.Path]::GetFullPath(
        (Join-Path $resolvedInstallRoot $nativeRelativePath))
    if (-not $resolvedPath.StartsWith(
            $installRootPrefix,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "DOTween Pro 锁定清单路径越过安装根：$relativePath。"
    }

    $expectedFiles[$normalizedRelativePath] = [pscustomobject]@{
        Path = $resolvedPath
        Length = [long]$record.length
        Sha256 = [string]$record.sha256
    }
}

$allFiles = @(Get-ChildItem -LiteralPath $resolvedInstallRoot -Recurse -File)
$actualPaths = @($allFiles | ForEach-Object {
        [System.IO.Path]::GetRelativePath($resolvedInstallRoot, $_.FullName).
            Replace([char]'\', [char]'/')
    })
$unexpectedPaths = @($actualPaths | Where-Object {
        -not $expectedFiles.ContainsKey($_)
    })
$missingPaths = @($expectedFiles.Keys | Where-Object {
        $_ -notin $actualPaths
    })
if ($unexpectedPaths.Count -ne 0 -or $missingPaths.Count -ne 0) {
    throw (
        "DOTween Pro 本机安装树与冻结清单不一致：" +
        "unexpected=[$($unexpectedPaths -join '；')] " +
        "missing=[$($missingPaths -join '；')]。")
}

foreach ($relativePath in @($expectedFiles.Keys)) {
    $expected = $expectedFiles[$relativePath]
    $file = Get-Item -LiteralPath $expected.Path
    $actualSha256 = (Get-FileHash -LiteralPath $expected.Path -Algorithm SHA256).
        Hash.ToLowerInvariant()
    if ($file.Length -ne $expected.Length -or
        $actualSha256 -cne $expected.Sha256) {
        throw (
            "DOTween Pro 本机文件身份不匹配：$relativePath；" +
            "length=$($file.Length)/$($expected.Length) " +
            "sha256=$actualSha256/$($expected.Sha256)。")
    }
}

$proMetaPath = Join-Path $resolvedInstallRoot 'DOTweenPro\DOTweenPro.dll.meta'
$proMeta = Get-Content -LiteralPath $proMetaPath -Raw -Encoding UTF8
$requiredOriginFields = @(
    "productId: $($contract.assetStoreProductId)",
    "packageName: $($contract.packageName)",
    "packageVersion: $($contract.proVersion)",
    "uploadId: $($contract.assetStoreUploadId)"
)
foreach ($field in $requiredOriginFields) {
    if (-not $proMeta.Contains($field, [StringComparison]::Ordinal)) {
        throw "DOTween Pro AssetOrigin 元数据缺少冻结字段：$field。"
    }
}

$missingMeta = @($allFiles | Where-Object {
        $_.Extension -cne '.meta' -and
        -not (Test-Path -LiteralPath ($_.FullName + '.meta'))
    })
$orphanMeta = @($allFiles | Where-Object {
        $_.Extension -ceq '.meta' -and
        -not (Test-Path -LiteralPath $_.FullName.Substring(0, $_.FullName.Length - 5))
    })
if ($missingMeta.Count -ne 0 -or $orphanMeta.Count -ne 0) {
    throw (
        "DOTween Pro 本机 Unity 元数据不闭合：" +
        "missing=$($missingMeta.Count) orphan=$($orphanMeta.Count)。")
}

$gitPath = @(Get-Command -Name git -CommandType Application -ErrorAction Stop)[0].Source
$trackedAssetArguments = @(
    '-C',
    $resolvedProject,
    'ls-files',
    '--',
    [string]$contract.installRoot,
    (([string]$contract.installRoot) + '.meta')
)
$trackedAssets = @(& $gitPath @trackedAssetArguments)
if ($LASTEXITCODE -ne 0) {
    throw '无法查询 DOTween Pro 本机目录的 Git 跟踪状态。'
}
if ($trackedAssets.Count -ne 0) {
    throw "DOTween Pro 付费本体不得被 Git 跟踪：$($trackedAssets -join '；')。"
}

foreach ($ignoredPath in @(
        (([string]$contract.installRoot) + '.meta'),
        (([string]$contract.installRoot) + '/DOTweenPro/DOTweenPro.dll'))) {
    & $gitPath -C $resolvedProject check-ignore -q -- $ignoredPath
    if ($LASTEXITCODE -ne 0) {
        throw "DOTween Pro 本机路径未受精确 Git 忽略：$ignoredPath。"
    }
}

$publicProjectSettingsLines = @(& $gitPath -C $resolvedProject show `
    ':ProjectSettings/ProjectSettings.asset')
if ($LASTEXITCODE -ne 0) {
    throw '无法读取 Git index 中的公开 ProjectSettings 基线。'
}
$publicProjectSettings = $publicProjectSettingsLines -join "`n"
foreach ($forbiddenSymbol in @(
        'DOTWEEN',
        'UNITASK_DOTWEEN_SUPPORT',
        'TGF_DOTWEEN_LICENSED_VALIDATED')) {
    if ($publicProjectSettings -match
        "(?<![A-Za-z0-9_])$forbiddenSymbol(?![A-Za-z0-9_])") {
        throw "公开项目设置不得携带本机授权资产符号：$forbiddenSymbol。"
    }
}

Write-Output (
    "[FRAMEWORK_DOTWEEN_LOCAL_PACKAGE_READY] " +
    "pro=$($contract.proVersion) core=$($contract.coreVersion) " +
    "files=$($allFiles.Count) archive=verified tracked=0")

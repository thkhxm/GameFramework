[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$dependencyFile = Join-Path $repositoryRoot 'Server\TGFReference\protocol\unity.dependencies.json'
if (-not (Test-Path -LiteralPath $dependencyFile -PathType Leaf)) {
    throw "缺少 Unity 协议依赖清单：$dependencyFile"
}

$document = Get-Content -LiteralPath $dependencyFile -Raw | ConvertFrom-Json
if ($document.schemaVersion -ne 1 -or @($document.packages).Count -ne 1) {
    throw 'Unity 协议依赖清单结构异常。'
}
$package = @($document.packages)[0]
if ($package.id -ne 'Google.Protobuf' -or $package.version -ne '3.36.0' -or
    $package.source -ne 'https://api.nuget.org/v3/index.json' -or $package.requiredTarget -ne 'netstandard2.0') {
    throw "Unity protobuf 依赖基线异常：$($package | ConvertTo-Json -Compress)"
}

$cacheRoot = Join-Path $PSScriptRoot '.cache\nuget-validation'
$packagePath = Join-Path $cacheRoot 'google.protobuf.3.36.0.nupkg'
New-Item -ItemType Directory -Path $cacheRoot -Force | Out-Null
if (-not (Test-Path -LiteralPath $packagePath -PathType Leaf)) {
    Invoke-WebRequest `
        -Uri 'https://api.nuget.org/v3-flatcontainer/google.protobuf/3.36.0/google.protobuf.3.36.0.nupkg' `
        -OutFile $packagePath
}
$actualSHA256 = (Get-FileHash -LiteralPath $packagePath -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actualSHA256 -ne $package.packageSHA256) {
    throw "Google.Protobuf 包摘要异常，要求 $($package.packageSHA256)，实际 $actualSHA256"
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$archive = [System.IO.Compression.ZipFile]::OpenRead($packagePath)
try {
    $targetEntry = $archive.Entries | Where-Object { $_.FullName -eq 'lib/netstandard2.0/Google.Protobuf.dll' } | Select-Object -First 1
    if (-not $targetEntry) {
        throw 'Google.Protobuf 3.36.0 缺少 netstandard2.0 运行库。'
    }
    $entryStream = $targetEntry.Open()
    try {
        $sha256 = [System.Security.Cryptography.SHA256]::Create()
        try {
            $assetSHA256 = ([System.BitConverter]::ToString($sha256.ComputeHash($entryStream))).Replace('-', '').ToLowerInvariant()
        } finally {
            $sha256.Dispose()
        }
    } finally {
        $entryStream.Dispose()
    }
} finally {
    $archive.Dispose()
}

$installedDll = Join-Path $repositoryRoot 'Assets\Packages\Google.Protobuf.3.36.0\lib\netstandard2.0\Google.Protobuf.dll'
if (-not (Test-Path -LiteralPath $installedDll -PathType Leaf)) {
    throw "Unity NuGet 还原目录缺少锁定运行库：$installedDll"
}
$installedAssetSHA256 = (Get-FileHash -LiteralPath $installedDll -Algorithm SHA256).Hash.ToLowerInvariant()
if ($installedAssetSHA256 -ne $assetSHA256) {
    throw "Unity 已还原 Google.Protobuf.dll 与官方包资产不一致，要求 $assetSHA256，实际 $installedAssetSHA256"
}

Write-Output "[TGF_UNITY_DEPENDENCY_READY] Google.Protobuf=$($package.version) target=$($package.requiredTarget) packageSha256=$actualSHA256 assetSha256=$assetSHA256"

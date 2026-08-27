[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..\..")).Path
)

$ErrorActionPreference = "Stop"
$projectRoot = (Resolve-Path -LiteralPath $ProjectPath).Path
$manifestPath = Join-Path $projectRoot "Packages\manifest.json"
$lockPath = Join-Path $projectRoot "Packages\packages-lock.json"
$nugetPackagesPath = Join-Path $projectRoot "Assets\packages.config"
$webGlSmokeLockPath = Join-Path $projectRoot "Tools\Build\WebGLSmoke\package-lock.json"

$manifest = Get-Content -Raw -LiteralPath $manifestPath | ConvertFrom-Json
$lock = Get-Content -Raw -LiteralPath $lockPath | ConvertFrom-Json

$gitDependencies = [ordered]@{
    "com.code-philosophy.hybridclr" = @{
        Version = "https://github.com/focus-creative-games/hybridclr_unity.git#v8.14.1"
        Hash = "a0e0b502c6c1b9ce2d0983181f4555e6149ae249"
    }
    "com.code-philosophy.luban" = @{
        Version = "https://github.com/focus-creative-games/luban_unity.git#v1.2.0"
        Hash = "061314200e2f03307c4d90b448e1de7b85431905"
    }
    "com.cysharp.unitask" = @{
        Version = "https://github.com/Cysharp/UniTask.git?path=src/UniTask/Assets/Plugins/UniTask#2.5.11"
        Hash = "2e993ff18f28c931602a07292df0b0804eebef99"
    }
    "com.github-glitchenzo.nugetforunity" = @{
        Version = "https://github.com/GlitchEnzo/NuGetForUnity.git?path=/src/NuGetForUnity#v4.5.0"
        Hash = "a7c6b49a0141a5bff9b1983e38137522ef61977d"
    }
    "com.github.messagepack-csharp" = @{
        Version = "https://github.com/MessagePack-CSharp/MessagePack-CSharp.git?path=src/MessagePack.UnityClient/Assets/Scripts/MessagePack#v3.1.7"
        Hash = "1b53ae8b7681340199faf337bcbb0eb5aed702de"
    }
    "com.tuyoogame.yooasset" = @{
        Version = "https://github.com/tuyoogame/YooAsset.git?path=Assets/YooAsset#2.3.19"
        Hash = "5df594f7dc2383735796d8816d636a9b82976ea2"
    }
}

foreach ($dependencyName in $gitDependencies.Keys)
{
    $expected = $gitDependencies[$dependencyName]
    $manifestProperty = $manifest.dependencies.PSObject.Properties[$dependencyName]
    $lockProperty = $lock.dependencies.PSObject.Properties[$dependencyName]
    if ($null -eq $manifestProperty -or $null -eq $lockProperty)
    {
        throw "包清单或锁文件缺少依赖：$dependencyName"
    }

    $lockEntry = $lockProperty.Value
    if ($manifestProperty.Value -ne $expected.Version -or $lockEntry.version -ne $expected.Version)
    {
        throw "依赖 $dependencyName 未锁定到规定来源：$($expected.Version)"
    }

    if ($lockEntry.source -ne "git" -or $lockEntry.depth -ne 0 -or $lockEntry.hash -ne $expected.Hash)
    {
        throw "依赖 $dependencyName 的来源、深度或提交哈希不符合规定。"
    }
}

$unityDependencies = [ordered]@{
    "com.unity.render-pipelines.universal" = "17.5.0"
    "com.unity.inputsystem" = "1.20.0"
    "com.unity.2d.animation" = "15.1.0"
    "com.unity.cinemachine" = "3.1.7"
    "com.unity.localization" = "1.5.12"
    "com.unity.burst" = "1.8.30"
    "com.unity.memoryprofiler" = "1.1.12"
    "com.unity.performance.profile-analyzer" = "1.4.0"
    "com.unity.test-framework" = "1.7.0"
}

foreach ($dependencyName in $unityDependencies.Keys)
{
    $expectedVersion = $unityDependencies[$dependencyName]
    $manifestProperty = $manifest.dependencies.PSObject.Properties[$dependencyName]
    $lockProperty = $lock.dependencies.PSObject.Properties[$dependencyName]
    if ($null -eq $manifestProperty -or $null -eq $lockProperty)
    {
        throw "官方包清单或锁文件缺少依赖：$dependencyName"
    }

    if ($manifestProperty.Value -ne $expectedVersion -or $lockProperty.Value.version -ne $expectedVersion -or $lockProperty.Value.depth -ne 0)
    {
        throw "官方包 $dependencyName 未在顶层锁定到 $expectedVersion。"
    }
}

$scriptableBuildPipeline = $lock.dependencies.PSObject.Properties["com.unity.scriptablebuildpipeline"].Value
if ($scriptableBuildPipeline.version -ne "2.6.1" -or $scriptableBuildPipeline.depth -ne 1)
{
    throw "YooAsset 与 Localization 共用的 Scriptable Build Pipeline 必须保持已解析版本 2.6.1、深度 1。"
}

[xml]$nugetPackages = Get-Content -Raw -LiteralPath $nugetPackagesPath
$expectedNugetPackages = [ordered]@{
    "MessagePack" = "3.1.7"
    "MessagePack.Annotations" = "3.1.7"
    "MessagePackAnalyzer" = "3.1.7"
    "Microsoft.NET.StringTools" = "17.11.4"
}

foreach ($packageName in $expectedNugetPackages.Keys)
{
    $entry = $nugetPackages.packages.package | Where-Object { $_.id -eq $packageName }
    if ($null -eq $entry -or $entry.version -ne $expectedNugetPackages[$packageName])
    {
        throw "NuGet 锁定配置缺少 $packageName $($expectedNugetPackages[$packageName])。"
    }
}

$webGlSmokeLock = Get-Content -Raw -LiteralPath $webGlSmokeLockPath |
    ConvertFrom-Json -AsHashtable
$playwrightPackage = $webGlSmokeLock['packages']['node_modules/playwright']
$playwrightCorePackage = $webGlSmokeLock['packages']['node_modules/playwright-core']
if ($webGlSmokeLock['lockfileVersion'] -ne 3 `
    -or $playwrightPackage['version'] -ne '1.62.1' `
    -or $playwrightCorePackage['version'] -ne '1.62.1' `
    -or $playwrightPackage['integrity'] -ne 'sha512-0M+L3LAD8/nm554LOla9Ayx0j0tmFZ0FBcoQ7F1VuVHpM/XpiC8RcDzBQB8W5+hA8L22THxELzeF+2WcUzvcLg==' `
    -or $playwrightCorePackage['integrity'] -ne 'sha512-wPYSwEBJY9GHraISXqyqtx0na0LpO3XEX7jNDhntbex7tzUS7kLnZsOlFruFJB4Hi/rhDMjXGqHewDZ68nYZVw==')
{
    throw 'WebGL 冒烟工具必须锁定 Playwright/Playwright Core 1.62.1 及其官方 npm 完整性摘要。'
}

Write-Output "[FRAMEWORK_PACKAGE_LOCK_READY] 包清单、锁文件与 NuGet 配置验证通过。"

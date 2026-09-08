[CmdletBinding()]
param(
    [switch]$VerifyOfficialNetwork
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SdkTooling.Common.ps1')

function Assert-True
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

function Invoke-SdkTool
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$ScriptPath,

        [Parameter(Mandatory = $true)]
        [string[]]$Arguments
    )

    $pwshPath = (Get-Command pwsh -ErrorAction Stop).Source
    $output = & $pwshPath -NoLogo -NoProfile -NonInteractive -File $ScriptPath @Arguments 2>&1 | Out-String
    return [pscustomobject]@{
        ExitCode = $LASTEXITCODE
        Output = $output.Trim()
    }
}

function Assert-ToolSuccess
{
    param(
        [Parameter(Mandatory = $true)]
        [object]$Result,

        [Parameter(Mandatory = $true)]
        [string]$Context
    )

    if ($Result.ExitCode -ne 0)
    {
        throw "$Context 失败：$($Result.Output)"
    }
}

function Assert-ToolFailure
{
    param(
        [Parameter(Mandatory = $true)]
        [object]$Result,

        [Parameter(Mandatory = $true)]
        [string]$Code,

        [Parameter(Mandatory = $true)]
        [string]$Context
    )

    if ($Result.ExitCode -eq 0 -or $Result.Output -notmatch [regex]::Escape("[$Code]"))
    {
        throw "$Context 未按预期以 [$Code] 失败：$($Result.Output)"
    }
}

function Copy-JsonValue
{
    param(
        [Parameter(Mandatory = $true)]
        [object]$Value
    )

    return (($Value | ConvertTo-Json -Depth 64 -Compress) | ConvertFrom-Json -AsHashtable -Depth 64)
}

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$catalogPath = Join-Path $repositoryRoot 'ThirdPartySdk\catalog\sdk-catalog.json'
$noneSelectionPath = Join-Path $repositoryRoot 'ThirdPartySdk\selections\sdk-none.json'
$androidSelectionPath = Join-Path $repositoryRoot 'ThirdPartySdk\selections\sdk-google-android.json'
$iosSelectionPath = Join-Path $repositoryRoot 'ThirdPartySdk\selections\sdk-apple-google-ios.json'
$noneLockPath = Join-Path $repositoryRoot 'ThirdPartySdk\locks\sdk-none.sdk-lock.json'
$androidLockPath = Join-Path $repositoryRoot 'ThirdPartySdk\locks\sdk-google-android.sdk-lock.json'
$iosLockPath = Join-Path $repositoryRoot 'ThirdPartySdk\locks\sdk-apple-google-ios.sdk-lock.json'
$resolveScript = Join-Path $PSScriptRoot 'Resolve-SdkSelection.ps1'
$restoreScript = Join-Path $PSScriptRoot 'Restore-SdkArtifacts.ps1'
$syncScript = Join-Path $PSScriptRoot 'Sync-SdkManifest.ps1'
$testRunsRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '.test-runs'))
$testRoot = [System.IO.Path]::GetFullPath((Join-Path $testRunsRoot ([Guid]::NewGuid().ToString('N'))))
$requiredPrefix = $testRunsRoot.TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
if (-not $testRoot.StartsWith($requiredPrefix, [System.StringComparison]::OrdinalIgnoreCase))
{
    throw '测试临时目录逃逸 Tools/SDK/.test-runs。'
}

$passed = [System.Collections.Generic.List[string]]::new()
[System.IO.Directory]::CreateDirectory($testRoot) | Out-Null
try
{
    foreach ($entry in @(
        @{ Selection = $noneSelectionPath; Lock = $noneLockPath; Name = 'sdk-none' },
        @{ Selection = $androidSelectionPath; Lock = $androidLockPath; Name = 'sdk-google-android' },
        @{ Selection = $iosSelectionPath; Lock = $iosLockPath; Name = 'sdk-apple-google-ios' }
    ))
    {
        $verify = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $catalogPath, '-SelectionPath', $entry.Selection, '-VerifyLockPath', $entry.Lock)
        Assert-ToolSuccess -Result $verify -Context "验证 $($entry.Name) lock"
    }
    $passed.Add('提交的三个 lock 可复算')

    $noneCache = Join-Path $testRoot 'sdk-none-cache'
    $noneRestore = Invoke-SdkTool -ScriptPath $restoreScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $noneLockPath, '-CachePath', $noneCache, '-Offline')
    Assert-ToolSuccess -Result $noneRestore -Context 'sdk-none 工件恢复'
    Assert-True -Condition (-not (Test-Path -LiteralPath $noneCache)) -Message 'sdk-none 不应创建工件缓存。'

    $firstLock = Join-Path $testRoot 'android-first.sdk-lock.json'
    $secondLock = Join-Path $testRoot 'android-second.sdk-lock.json'
    $first = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $catalogPath, '-SelectionPath', $androidSelectionPath, '-OutputPath', $firstLock)
    $second = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $catalogPath, '-SelectionPath', $androidSelectionPath, '-OutputPath', $secondLock)
    Assert-ToolSuccess -Result $first -Context '第一次确定性解析'
    Assert-ToolSuccess -Result $second -Context '第二次确定性解析'
    Assert-True -Condition (Test-ByteArrayEqual -Left ([System.IO.File]::ReadAllBytes($firstLock)) -Right ([System.IO.File]::ReadAllBytes($secondLock))) -Message '相同输入生成了不同 lock 字节。'
    $originalCulture = [System.Globalization.CultureInfo]::CurrentCulture
    $originalUiCulture = [System.Globalization.CultureInfo]::CurrentUICulture
    try
    {
        [System.Globalization.CultureInfo]::CurrentCulture = [System.Globalization.CultureInfo]::GetCultureInfo('tr-TR')
        [System.Globalization.CultureInfo]::CurrentUICulture = [System.Globalization.CultureInfo]::GetCultureInfo('tr-TR')
        $turkishResult = Resolve-SdkGraph -CatalogPath $catalogPath -SelectionPath $androidSelectionPath
        [System.Globalization.CultureInfo]::CurrentCulture = [System.Globalization.CultureInfo]::GetCultureInfo('en-US')
        [System.Globalization.CultureInfo]::CurrentUICulture = [System.Globalization.CultureInfo]::GetCultureInfo('en-US')
        $englishResult = Resolve-SdkGraph -CatalogPath $catalogPath -SelectionPath $androidSelectionPath
        Assert-True -Condition (Test-ByteArrayEqual -Left $turkishResult.Bytes -Right $englishResult.Bytes) -Message '不同文化设置生成了不同 lock 字节。'
    }
    finally
    {
        [System.Globalization.CultureInfo]::CurrentCulture = $originalCulture
        [System.Globalization.CultureInfo]::CurrentUICulture = $originalUiCulture
    }
    $passed.Add('解析字节确定性')

    $androidLock = (Read-SdkJsonFile -Path $androidLockPath -RequireUtf8Lf).Data
    $androidEdm = $androidLock.nodes | Where-Object { $_.id -eq 'pkg.edm4u' }
    $expectedAndroidRequiredBy = @('sdk.advertisements.google-mobile-ads', 'sdk.analytics.firebase', 'sdk.authentication.play-games')
    Assert-True -Condition ((@($androidEdm.requiredBy) -join "`n") -ceq ($expectedAndroidRequiredBy -join "`n")) -Message 'Android 组合的 EDM4U requiredBy 并集不正确。'
    $iosLock = (Read-SdkJsonFile -Path $iosLockPath -RequireUtf8Lf).Data
    $iosEdm = $iosLock.nodes | Where-Object { $_.id -eq 'pkg.edm4u' }
    Assert-True -Condition ((@($iosEdm.requiredBy) -join "`n") -ceq (@('sdk.advertisements.google-mobile-ads', 'sdk.analytics.firebase') -join "`n")) -Message 'iOS Apple/Google 组合的 EDM4U requiredBy 并集不正确。'
    Assert-True -Condition ($iosLock.composition.providerId -contains 'apple') -Message 'iOS 组合缺少 Apple composition。'
    $reducedSelection = Copy-JsonValue -Value (Read-SdkJsonFile -Path $androidSelectionPath -RequireUtf8Lf).Data
    $reducedSelection.selectionId = 'sdk-google-android-without-play-games'
    $reducedSelection.selectedNodes = @('sdk.advertisements.google-mobile-ads', 'sdk.analytics.firebase')
    [void]$reducedSelection.configRefs.Remove('sdk.authentication.play-games')
    $reducedSelectionPath = Join-Path $testRoot 'reduced-selection.json'
    $reducedLockPath = Join-Path $testRoot 'reduced.sdk-lock.json'
    Write-AtomicBytes -Path $reducedSelectionPath -Bytes (Get-CanonicalJsonBytes -Value $reducedSelection)
    $reducedResult = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $catalogPath, '-SelectionPath', $reducedSelectionPath, '-OutputPath', $reducedLockPath)
    Assert-ToolSuccess -Result $reducedResult -Context '移除 PGS 后重算共享闭包'
    $reducedLock = (Read-SdkJsonFile -Path $reducedLockPath -RequireUtf8Lf).Data
    $reducedEdm = $reducedLock.nodes | Where-Object { $_.id -eq 'pkg.edm4u' }
    Assert-True -Condition ((@($reducedEdm.requiredBy) -join "`n") -ceq (@('sdk.advertisements.google-mobile-ads', 'sdk.analytics.firebase') -join "`n")) -Message '移除 PGS 后 EDM4U 未按剩余能力保留。'
    Assert-True -Condition (-not ($reducedLock.nodes.id -contains 'pkg.google-play-games')) -Message '移除 PGS 后仍残留其独占包。'
    $noneLock = (Read-SdkJsonFile -Path $noneLockPath -RequireUtf8Lf).Data
    Assert-True -Condition (@($noneLock.nodes | Where-Object { $_.id -eq 'pkg.edm4u' }).Count -eq 0) -Message 'sdk-none 仍包含 EDM4U。'
    $passed.Add('Apple/Google、共享依赖保留与归零移除')

    $catalogRecord = Read-SdkJsonFile -Path $catalogPath -RequireUtf8Lf
    $unknownSelection = Copy-JsonValue -Value (Read-SdkJsonFile -Path $noneSelectionPath -RequireUtf8Lf).Data
    $unknownSelection.unexpected = $true
    $unknownSelectionPath = Join-Path $testRoot 'unknown-selection.json'
    Write-AtomicBytes -Path $unknownSelectionPath -Bytes (Get-CanonicalJsonBytes -Value $unknownSelection)
    $unknownResult = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $catalogPath, '-SelectionPath', $unknownSelectionPath, '-OutputPath', (Join-Path $testRoot 'unknown.lock.json'))
    Assert-ToolFailure -Result $unknownResult -Code 'SDK_UNKNOWN_FIELD' -Context '未知字段检查'

    $cycleCatalog = Copy-JsonValue -Value $catalogRecord.Data
    ($cycleCatalog.nodes | Where-Object { $_.id -eq 'pkg.edm4u' }).dependencies = @('pkg.firebase-app')
    $cycleCatalogPath = Join-Path $testRoot 'cycle-catalog.json'
    Write-AtomicBytes -Path $cycleCatalogPath -Bytes (Get-CanonicalJsonBytes -Value $cycleCatalog)
    $cycleResult = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $cycleCatalogPath, '-SelectionPath', $androidSelectionPath, '-OutputPath', (Join-Path $testRoot 'cycle.lock.json'))
    Assert-ToolFailure -Result $cycleResult -Code 'SDK_DEPENDENCY_CYCLE' -Context '循环检查'

    $platformSelection = Copy-JsonValue -Value (Read-SdkJsonFile -Path $iosSelectionPath -RequireUtf8Lf).Data
    $platformSelection.selectionId = 'sdk-invalid-ios-play-games'
    $platformSelection.selectedNodes = @('sdk.authentication.play-games')
    $platformSelection.configRefs = [ordered]@{ 'sdk.authentication.play-games' = 'project-config:test' }
    $platformSelectionPath = Join-Path $testRoot 'platform-selection.json'
    Write-AtomicBytes -Path $platformSelectionPath -Bytes (Get-CanonicalJsonBytes -Value $platformSelection)
    $platformResult = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $catalogPath, '-SelectionPath', $platformSelectionPath, '-OutputPath', (Join-Path $testRoot 'platform.lock.json'))
    Assert-ToolFailure -Result $platformResult -Code 'SDK_PLATFORM_CONFLICT' -Context '平台冲突检查'

    $conflictCatalog = Copy-JsonValue -Value $catalogRecord.Data
    $conflictingNode = Copy-JsonValue -Value ($conflictCatalog.nodes | Where-Object { $_.id -eq 'pkg.google-mobile-ads' })
    $conflictingNode.id = 'pkg.google-mobile-ads-conflict'
    $conflictingNode.version = '11.4.1'
    $conflictingNode.manifestDependency.value = 'https://github.com/googleads/googleads-mobile-unity.git?path=packages/com.google.ads.mobile#aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'
    ($conflictingNode.claims | Where-Object { $_.kind -eq 'upmPackage' }).version = '11.4.1'
    ($conflictingNode.claims | Where-Object { $_.kind -eq 'upmPackage' }).source = $conflictingNode.manifestDependency.value
    $conflictCatalog.nodes = @($conflictCatalog.nodes) + @($conflictingNode)
    $provider = $conflictCatalog.nodes | Where-Object { $_.id -eq 'sdk.advertisements.google-mobile-ads' }
    $provider.dependencies = @($provider.dependencies) + @($conflictingNode.id)
    $conflictCatalogPath = Join-Path $testRoot 'conflict-catalog.json'
    Write-AtomicBytes -Path $conflictCatalogPath -Bytes (Get-CanonicalJsonBytes -Value $conflictCatalog)
    $conflictResult = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $conflictCatalogPath, '-SelectionPath', $androidSelectionPath, '-OutputPath', (Join-Path $testRoot 'conflict.lock.json'))
    Assert-ToolFailure -Result $conflictResult -Code 'SDK_VERSION_CONFLICT' -Context '版本冲突检查'
    $passed.Add('未知字段、循环、平台与版本冲突拒绝')

    $driftLock = Copy-JsonValue -Value $androidLock
    $driftLock.sdkGraphSha256 = ('0' * 64)
    $driftLockPath = Join-Path $testRoot 'drift.sdk-lock.json'
    Write-AtomicBytes -Path $driftLockPath -Bytes (Get-CanonicalJsonBytes -Value $driftLock)
    $fixtureManifest = Join-Path $testRoot 'manifest.json'
    $fixturePackagesLock = Join-Path $testRoot 'packages-lock.json'
    Copy-Item -LiteralPath (Join-Path $repositoryRoot 'Packages\manifest.json') -Destination $fixtureManifest
    Copy-Item -LiteralPath (Join-Path $repositoryRoot 'Packages\packages-lock.json') -Destination $fixturePackagesLock
    $driftResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $driftLockPath, '-ManifestPath', $fixtureManifest, '-PackagesLockPath', $fixturePackagesLock)
    Assert-ToolFailure -Result $driftResult -Code 'SDK_GRAPH_HASH_DRIFT' -Context '图摘要漂移检查'

    $manifestBeforePlan = Get-FileSha256Hex -Path $fixtureManifest
    $packagesLockBefore = Get-FileSha256Hex -Path $fixturePackagesLock
    $fragmentPath = Join-Path $testRoot 'manifest-fragment.json'
    $compositionPath = Join-Path $testRoot 'composition-fragment.json'
    $planResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $androidLockPath, '-ManifestPath', $fixtureManifest, '-PackagesLockPath', $fixturePackagesLock, '-ManifestFragmentOutputPath', $fragmentPath, '-CompositionFragmentOutputPath', $compositionPath)
    Assert-ToolSuccess -Result $planResult -Context 'manifest 默认 Plan'
    $plan = $planResult.Output | ConvertFrom-Json -AsHashtable
    Assert-True -Condition ($plan.mode -ceq 'plan' -and $plan.action -ceq 'update') -Message '默认同步未保持 Plan 模式。'
    Assert-True -Condition ($plan.packagesLock.state -ceq 'resolve-required') -Message '非默认选择未报告 packages-lock 需要 Resolve。'
    Assert-True -Condition ((Get-FileSha256Hex -Path $fixtureManifest) -ceq $manifestBeforePlan) -Message 'Plan 模式修改了 manifest。'
    Assert-True -Condition ((Get-FileSha256Hex -Path $fixturePackagesLock) -ceq $packagesLockBefore) -Message 'Plan 模式修改了 packages-lock。'
    $fragment = (Read-SdkJsonFile -Path $fragmentPath -RequireUtf8Lf).Data
    $composition = (Read-SdkJsonFile -Path $compositionPath -RequireUtf8Lf).Data
    Assert-True -Condition ($fragment.dependencies.Count -eq 8) -Message 'Android manifest 片段依赖数量不正确。'
    Assert-True -Condition ($composition.providers.Count -eq 3) -Message 'Android composition 片段 provider 数量不正确。'

    $badCasResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $androidLockPath, '-ManifestPath', $fixtureManifest, '-PackagesLockPath', $fixturePackagesLock, '-Apply', '-ExpectedManifestSha256', ('f' * 64))
    Assert-ToolFailure -Result $badCasResult -Code 'SDK_MANIFEST_CAS_MISMATCH' -Context 'manifest CAS 冲突'
    Assert-True -Condition ((Get-FileSha256Hex -Path $fixtureManifest) -ceq $manifestBeforePlan) -Message '失败的 CAS 修改了 manifest。'

    $foreignCasLock = "$fixtureManifest.sdk-sync.lock"
    [System.IO.File]::WriteAllBytes($foreignCasLock, (Get-Utf8Bytes -Text '外部持有'))
    $busyCasResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $androidLockPath, '-ManifestPath', $fixtureManifest, '-PackagesLockPath', $fixturePackagesLock, '-Apply', '-ExpectedManifestSha256', $manifestBeforePlan)
    Assert-ToolFailure -Result $busyCasResult -Code 'SDK_MANIFEST_CAS_BUSY' -Context 'manifest CAS 锁冲突'
    Assert-True -Condition (Test-Path -LiteralPath $foreignCasLock) -Message '同步器删除了其他进程持有的 CAS 锁。'
    Remove-Item -LiteralPath $foreignCasLock -Force

    $applyResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $androidLockPath, '-ManifestPath', $fixtureManifest, '-PackagesLockPath', $fixturePackagesLock, '-Apply', '-ExpectedManifestSha256', $manifestBeforePlan)
    Assert-ToolSuccess -Result $applyResult -Context 'manifest CAS Apply'
    $appliedManifest = (Read-SdkJsonFile -Path $fixtureManifest).Data
    Assert-True -Condition ($appliedManifest.dependencies.Contains('com.google.external-dependency-manager')) -Message 'Apply 缺少 EDM4U。'
    Assert-True -Condition ($appliedManifest.dependencies.Contains('com.code-philosophy.hybridclr')) -Message 'Apply 丢失非 SDK 根依赖。'
    Assert-True -Condition ((Get-FileSha256Hex -Path $fixturePackagesLock) -ceq $packagesLockBefore) -Message 'Apply 修改了 packages-lock。'

    $appliedManifestSha = Get-FileSha256Hex -Path $fixtureManifest
    $removeResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $noneLockPath, '-ManifestPath', $fixtureManifest, '-PackagesLockPath', $fixturePackagesLock, '-Apply', '-ExpectedManifestSha256', $appliedManifestSha)
    Assert-ToolSuccess -Result $removeResult -Context '回到 sdk-none'
    $noneManifest = (Read-SdkJsonFile -Path $fixtureManifest).Data
    Assert-True -Condition (-not $noneManifest.dependencies.Contains('com.google.external-dependency-manager')) -Message '回到 sdk-none 后仍残留 EDM4U。'
    Assert-True -Condition (-not $noneManifest.dependencies.Contains('com.tgf.sdk.analytics.firebase')) -Message '回到 sdk-none 后仍残留 adapter。'
    Assert-True -Condition ($noneManifest.dependencies.Contains('com.code-philosophy.hybridclr')) -Message '回到 sdk-none 时误删非 SDK 根依赖。'
    $passed.Add('Plan、CAS Apply、片段与 sdk-none 卸载')

    $unknownManifest = Copy-JsonValue -Value $noneManifest
    $unknownManifest.dependencies['com.tgf.sdk.unknown'] = 'file:../LocalPackages/com.tgf.sdk.unknown'
    $unknownManifestPath = Join-Path $testRoot 'unknown-manifest.json'
    Write-AtomicBytes -Path $unknownManifestPath -Bytes (Get-OrderedJsonBytes -Value $unknownManifest -Pretty)
    $unknownManifestResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $noneLockPath, '-ManifestPath', $unknownManifestPath, '-PackagesLockPath', $fixturePackagesLock)
    Assert-ToolFailure -Result $unknownManifestResult -Code 'SDK_UNKNOWN_MANAGED_PACKAGE' -Context '未知 SDK 残留检查'

    $unknownPackagesLock = Copy-JsonValue -Value (Read-SdkJsonFile -Path $fixturePackagesLock).Data
    $unknownPackagesLock.dependencies['com.tgf.sdk.unknown'] = [ordered]@{
        dependencies = [ordered]@{}
        depth = 0
        source = 'local'
        version = 'file:../LocalPackages/com.tgf.sdk.unknown'
    }
    $unknownPackagesLockPath = Join-Path $testRoot 'unknown-packages-lock.json'
    Write-AtomicBytes -Path $unknownPackagesLockPath -Bytes (Get-OrderedJsonBytes -Value $unknownPackagesLock -Pretty)
    $unknownLockResult = Invoke-SdkTool -ScriptPath $syncScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $noneLockPath, '-ManifestPath', $fixtureManifest, '-PackagesLockPath', $unknownPackagesLockPath)
    Assert-ToolFailure -Result $unknownLockResult -Code 'SDK_UNKNOWN_MANAGED_PACKAGE' -Context 'packages-lock 未知 SDK 残留检查'

    $artifactCatalog = Copy-JsonValue -Value $catalogRecord.Data
    $artifactBytes = Get-Utf8Bytes -Text '可重复的工件夹具'
    $artifact = $artifactCatalog.artifacts | Where-Object { $_.id -eq 'artifact.edm4u' }
    $artifact.fileName = 'fixture-edm4u.tgz'
    $artifact.length = $artifactBytes.Length
    $artifact.sha256 = Get-Sha256HexFromBytes -Bytes $artifactBytes
    $artifact.sourceUri = 'https://example.invalid/fixture-edm4u.tgz'
    $edmNode = $artifactCatalog.nodes | Where-Object { $_.id -eq 'pkg.edm4u' }
    $edmClaim = $edmNode.claims | Where-Object { $_.kind -eq 'upmPackage' }
    $edmClaim.sha256 = $artifact.sha256
    $edmClaim.source = $artifact.sourceUri
    $artifactCatalogPath = Join-Path $testRoot 'artifact-catalog.json'
    Write-AtomicBytes -Path $artifactCatalogPath -Bytes (Get-CanonicalJsonBytes -Value $artifactCatalog)
    $artifactLockPath = Join-Path $testRoot 'artifact.sdk-lock.json'
    $artifactLockResult = Invoke-SdkTool -ScriptPath $resolveScript -Arguments @('-CatalogPath', $artifactCatalogPath, '-SelectionPath', $androidSelectionPath, '-OutputPath', $artifactLockPath)
    Assert-ToolSuccess -Result $artifactLockResult -Context '工件夹具 lock'
    $artifactCache = Join-Path $testRoot 'artifact-cache'
    [System.IO.Directory]::CreateDirectory($artifactCache) | Out-Null
    $artifactFile = Join-Path $artifactCache $artifact.fileName
    [System.IO.File]::WriteAllBytes($artifactFile, $artifactBytes)
    $restoreResult = Invoke-SdkTool -ScriptPath $restoreScript -Arguments @('-CatalogPath', $artifactCatalogPath, '-LockPath', $artifactLockPath, '-CachePath', $artifactCache, '-ArtifactId', 'artifact.edm4u', '-Offline')
    Assert-ToolSuccess -Result $restoreResult -Context '离线工件复验'
    [System.IO.File]::WriteAllBytes($artifactFile, (Get-Utf8Bytes -Text '长度相异的漂移'))
    $restoreDriftResult = Invoke-SdkTool -ScriptPath $restoreScript -Arguments @('-CatalogPath', $artifactCatalogPath, '-LockPath', $artifactLockPath, '-CachePath', $artifactCache, '-ArtifactId', 'artifact.edm4u', '-Offline')
    Assert-ToolFailure -Result $restoreDriftResult -Code 'SDK_ARTIFACT_HASH_DRIFT' -Context '工件摘要漂移检查'
    $passed.Add('官方工件缓存长度与摘要门禁')

    if ($VerifyOfficialNetwork)
    {
        $networkCache = Join-Path $testRoot 'official-network-cache'
        foreach ($officialArtifactId in @('artifact.google-mobile-ads', 'artifact.google-play-games'))
        {
            $networkResult = Invoke-SdkTool -ScriptPath $restoreScript -Arguments @('-CatalogPath', $catalogPath, '-LockPath', $androidLockPath, '-CachePath', $networkCache, '-ArtifactId', $officialArtifactId)
            Assert-ToolSuccess -Result $networkResult -Context "官方网络恢复 $officialArtifactId"
        }
        $passed.Add('PGS/GMA 官方下载恢复实测')
    }

    $summary = [ordered]@{
        checks = $passed.ToArray()
        count = $passed.Count
        marker = 'TGF_SDK_TOOLING_TEST_READY'
        status = 'ok'
    }
    ConvertTo-CanonicalJsonText -Value $summary
}
finally
{
    if (Test-Path -LiteralPath $testRoot)
    {
        $resolvedTestRoot = (Resolve-Path -LiteralPath $testRoot).Path
        if (-not $resolvedTestRoot.StartsWith($requiredPrefix, [System.StringComparison]::OrdinalIgnoreCase))
        {
            throw '拒绝删除未验证的测试临时目录。'
        }
        Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force
    }
    if ((Test-Path -LiteralPath $testRunsRoot -PathType Container) -and @(Get-ChildItem -LiteralPath $testRunsRoot -Force).Count -eq 0)
    {
        Remove-Item -LiteralPath $testRunsRoot -Force
    }
}

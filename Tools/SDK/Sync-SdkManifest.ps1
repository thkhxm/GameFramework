[CmdletBinding()]
param(
    [string]$CatalogPath = (Join-Path $PSScriptRoot '..\..\ThirdPartySdk\catalog\sdk-catalog.json'),

    [string]$LockPath = (Join-Path $PSScriptRoot '..\..\ThirdPartySdk\locks\sdk-none.sdk-lock.json'),

    [string]$ManifestPath = (Join-Path $PSScriptRoot '..\..\Packages\manifest.json'),

    [string]$PackagesLockPath,

    [switch]$Apply,

    [string]$ExpectedManifestSha256,

    [string]$PlanOutputPath,

    [string]$ManifestFragmentOutputPath,

    [string]$CompositionFragmentOutputPath
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SdkTooling.Common.ps1')

function Get-ManifestState
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [object]$CatalogInfo,

        [Parameter(Mandatory = $true)]
        [System.Collections.IDictionary]$Lock
    )

    $record = Read-SdkJsonFile -Path $Path
    $manifest = $record.Data
    if (-not $manifest.Contains('dependencies') -or $manifest.dependencies -isnot [System.Collections.IDictionary])
    {
        Throw-SdkToolingError -Code 'SDK_MANIFEST_SCHEMA' -Message 'Unity manifest 缺少 dependencies 对象。'
    }

    $knownValues = @{}
    foreach ($nodeId in $CatalogInfo.NodeMap.Keys)
    {
        $dependency = $CatalogInfo.NodeMap[$nodeId].manifestDependency
        if ($null -eq $dependency)
        {
            continue
        }
        $packageId = [string]$dependency.packageId
        if (-not $knownValues.ContainsKey($packageId))
        {
            $knownValues[$packageId] = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        }
        [void]$knownValues[$packageId].Add([string]$dependency.value)
    }

    $currentDependencies = [ordered]@{}
    foreach ($manifestKey in $manifest.dependencies.Keys)
    {
        $packageId = [string]$manifestKey
        $value = $manifest.dependencies[$packageId]
        if ($value -isnot [string] -or [string]::IsNullOrWhiteSpace([string]$value))
        {
            Throw-SdkToolingError -Code 'SDK_MANIFEST_SCHEMA' -Message "manifest dependency 必须是非空字符串：$packageId"
        }
        $currentDependencies[$packageId] = [string]$value

        $matchesManagedPrefix = $false
        foreach ($prefix in $CatalogInfo.ManagedPackagePrefixes)
        {
            if ($packageId.StartsWith($prefix, [System.StringComparison]::Ordinal))
            {
                $matchesManagedPrefix = $true
                break
            }
        }
        if ($matchesManagedPrefix -and -not $knownValues.ContainsKey($packageId))
        {
            Throw-SdkToolingError -Code 'SDK_UNKNOWN_MANAGED_PACKAGE' -Message "manifest 包含 catalog 未声明的 SDK 根依赖：$packageId"
        }
        if ($knownValues.ContainsKey($packageId) -and -not $knownValues[$packageId].Contains([string]$value))
        {
            Throw-SdkToolingError -Code 'SDK_MANAGED_SOURCE_DRIFT' -Message "manifest 中 $packageId 的来源不属于当前 catalog。"
        }
    }

    $desiredDependencies = [ordered]@{}
    $desiredRequiredBy = @{}
    foreach ($dependency in $Lock.manifestDependencies)
    {
        $packageId = [string]$dependency.packageId
        $desiredDependencies[$packageId] = [string]$dependency.value
        $desiredRequiredBy[$packageId] = @($dependency.requiredBy)
    }

    $nextDependencies = [ordered]@{}
    foreach ($packageId in $currentDependencies.Keys)
    {
        if (-not $knownValues.ContainsKey($packageId))
        {
            $nextDependencies[$packageId] = $currentDependencies[$packageId]
        }
    }
    foreach ($packageId in @(Get-OrdinalSortedStrings -Value $desiredDependencies.Keys))
    {
        $nextDependencies[$packageId] = $desiredDependencies[$packageId]
    }

    $added = [System.Collections.Generic.List[object]]::new()
    $removed = [System.Collections.Generic.List[object]]::new()
    $retained = [System.Collections.Generic.List[object]]::new()
    $updated = [System.Collections.Generic.List[object]]::new()
    foreach ($packageId in @(Get-OrdinalSortedStrings -Value $knownValues.Keys))
    {
        $hasCurrent = $currentDependencies.Contains($packageId)
        $hasDesired = $desiredDependencies.Contains($packageId)
        if (-not $hasCurrent -and $hasDesired)
        {
            $added.Add([ordered]@{ packageId = $packageId; requiredBy = $desiredRequiredBy[$packageId]; value = $desiredDependencies[$packageId] })
        }
        elseif ($hasCurrent -and -not $hasDesired)
        {
            $removed.Add([ordered]@{ packageId = $packageId; value = $currentDependencies[$packageId] })
        }
        elseif ($hasCurrent -and $hasDesired -and $currentDependencies[$packageId] -cne $desiredDependencies[$packageId])
        {
            $updated.Add([ordered]@{ currentValue = $currentDependencies[$packageId]; nextValue = $desiredDependencies[$packageId]; packageId = $packageId; requiredBy = $desiredRequiredBy[$packageId] })
        }
        elseif ($hasCurrent -and $hasDesired)
        {
            $retained.Add([ordered]@{ packageId = $packageId; requiredBy = $desiredRequiredBy[$packageId]; value = $desiredDependencies[$packageId] })
        }
    }

    $nextManifest = [ordered]@{}
    foreach ($key in $manifest.Keys)
    {
        if ([string]$key -cne 'dependencies')
        {
            $nextManifest[[string]$key] = $manifest[$key]
        }
    }
    $nextManifest.dependencies = $nextDependencies
    $nextBytes = Get-OrderedJsonBytes -Value $nextManifest -Pretty

    return [pscustomobject]@{
        Record = $record
        Manifest = $manifest
        CurrentDependencies = $currentDependencies
        DesiredDependencies = $desiredDependencies
        DesiredRequiredBy = $desiredRequiredBy
        NextManifest = $nextManifest
        NextBytes = $nextBytes
        NextSha256 = Get-Sha256HexFromBytes -Bytes $nextBytes
        Added = $added.ToArray()
        Removed = $removed.ToArray()
        Retained = $retained.ToArray()
        Updated = $updated.ToArray()
        ManagedPackageIds = @(Get-OrdinalSortedStrings -Value $knownValues.Keys)
    }
}

function Get-PackagesLockObservation
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [object]$CatalogInfo,

        [Parameter(Mandatory = $true)]
        [System.Collections.IDictionary]$DesiredDependencies,

        [Parameter(Mandatory = $true)]
        [string[]]$ManagedPackageIds
    )

    $knownIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($packageId in $ManagedPackageIds)
    {
        [void]$knownIds.Add($packageId)
    }
    $expectedIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($packageId in $DesiredDependencies.Keys)
    {
        [void]$expectedIds.Add([string]$packageId)
    }

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf))
    {
        return [pscustomobject]@{
            Sha256 = $null
            State = 'missing'
            CurrentManagedPackageIds = @()
            ExpectedManagedPackageIds = @(Get-OrdinalSortedStrings -Value $expectedIds)
        }
    }

    $record = Read-SdkJsonFile -Path $Path
    if (-not $record.Data.Contains('dependencies') -or $record.Data.dependencies -isnot [System.Collections.IDictionary])
    {
        Throw-SdkToolingError -Code 'SDK_PACKAGES_LOCK_SCHEMA' -Message 'packages-lock.json 缺少 dependencies 对象。'
    }

    $currentIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $rootEntriesMatch = $true
    foreach ($lockKey in $record.Data.dependencies.Keys)
    {
        $packageId = [string]$lockKey
        $matchesManagedPrefix = $false
        foreach ($prefix in $CatalogInfo.ManagedPackagePrefixes)
        {
            if ($packageId.StartsWith($prefix, [System.StringComparison]::Ordinal))
            {
                $matchesManagedPrefix = $true
                break
            }
        }
        if (-not $matchesManagedPrefix)
        {
            continue
        }
        if (-not $knownIds.Contains($packageId))
        {
            Throw-SdkToolingError -Code 'SDK_UNKNOWN_MANAGED_PACKAGE' -Message "packages-lock 包含 catalog 未声明的 SDK 包：$packageId"
        }
        $entry = $record.Data.dependencies[$packageId]
        if ($entry -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_PACKAGES_LOCK_SCHEMA' -Message "packages-lock 条目必须是对象：$packageId"
        }
        [void]$currentIds.Add($packageId)
        if (-not $expectedIds.Contains($packageId))
        {
            $rootEntriesMatch = $false
            continue
        }
        if (-not $entry.Contains('version') -or $entry.version -isnot [string] -or $entry.version -cne $DesiredDependencies[$packageId])
        {
            $rootEntriesMatch = $false
        }
        if (-not $entry.Contains('depth') -or [long]$entry.depth -ne 0)
        {
            $rootEntriesMatch = $false
        }
    }
    if ($currentIds.Count -ne $expectedIds.Count)
    {
        $rootEntriesMatch = $false
    }
    else
    {
        foreach ($packageId in $expectedIds)
        {
            if (-not $currentIds.Contains($packageId))
            {
                $rootEntriesMatch = $false
                break
            }
        }
    }

    return [pscustomobject]@{
        Sha256 = [string]$record.Sha256
        State = $(if ($rootEntriesMatch) { 'root-set-matches' } else { 'resolve-required' })
        CurrentManagedPackageIds = @(Get-OrdinalSortedStrings -Value $currentIds)
        ExpectedManagedPackageIds = @(Get-OrdinalSortedStrings -Value $expectedIds)
    }
}

try
{
    if ($Apply)
    {
        Assert-Sha256 -Value $ExpectedManifestSha256 -JsonPath '-ExpectedManifestSha256'
    }
    elseif (-not [string]::IsNullOrWhiteSpace($ExpectedManifestSha256))
    {
        Throw-SdkToolingError -Code 'SDK_CAS_ARGUMENT' -Message '-ExpectedManifestSha256 只能与显式 -Apply 一起使用。'
    }

    $lockInfo = Import-SdkLock -Path $LockPath -CatalogPath $CatalogPath
    $manifestFullPath = [System.IO.Path]::GetFullPath($ManifestPath)
    if ([string]::IsNullOrWhiteSpace($PackagesLockPath))
    {
        $PackagesLockPath = Join-Path ([System.IO.Path]::GetDirectoryName($manifestFullPath)) 'packages-lock.json'
    }
    $packagesLockFullPath = [System.IO.Path]::GetFullPath($PackagesLockPath)
    if ($packagesLockFullPath -ceq $manifestFullPath)
    {
        Throw-SdkToolingError -Code 'SDK_PACKAGES_LOCK_POLICY' -Message 'packages-lock.json 路径不得与 manifest 路径相同。'
    }

    $state = Get-ManifestState -Path $manifestFullPath -CatalogInfo $lockInfo.CatalogInfo -Lock $lockInfo.Lock
    $packagesLockObservation = Get-PackagesLockObservation -Path $packagesLockFullPath -CatalogInfo $lockInfo.CatalogInfo -DesiredDependencies $state.DesiredDependencies -ManagedPackageIds $state.ManagedPackageIds
    $packagesLockBefore = $packagesLockObservation.Sha256
    $manifestFragment = [ordered]@{
        dependencies = $state.DesiredDependencies
        managedPackageIds = $state.ManagedPackageIds
        schemaVersion = 1
        sdkGraphSha256 = [string]$lockInfo.Lock.sdkGraphSha256
        selectionId = [string]$lockInfo.Lock.selectionId
        target = [string]$lockInfo.Lock.target
    }
    $compositionFragment = [ordered]@{
        providers = $lockInfo.Lock.composition
        schemaVersion = 1
        sdkGraphSha256 = [string]$lockInfo.Lock.sdkGraphSha256
        selectionId = [string]$lockInfo.Lock.selectionId
        target = [string]$lockInfo.Lock.target
    }

    $changeCount = $state.Added.Count + $state.Removed.Count + $state.Updated.Count
    $plan = [ordered]@{
        action = $(if ($changeCount -eq 0 -and $state.Record.Sha256 -ceq $state.NextSha256) { 'none' } else { 'update' })
        apply = [ordered]@{
            expectedManifestSha256 = [string]$state.Record.Sha256
            explicitSwitchRequired = $true
        }
        catalogSha256 = [string]$lockInfo.Lock.catalogSha256
        changes = [ordered]@{
            added = $state.Added
            removed = $state.Removed
            retained = $state.Retained
            updated = $state.Updated
        }
        compositionFragment = $compositionFragment
        currentManifestSha256 = [string]$state.Record.Sha256
        lockSha256 = [string]$lockInfo.Record.Sha256
        manifestFragment = $manifestFragment
        mode = 'plan'
        nextManifestSha256 = [string]$state.NextSha256
        packagesLock = [ordered]@{
            currentManagedPackageIds = $packagesLockObservation.CurrentManagedPackageIds
            expectedManagedPackageIds = $packagesLockObservation.ExpectedManagedPackageIds
            path = $packagesLockFullPath
            sha256 = $packagesLockBefore
            state = $packagesLockObservation.State
            writePolicy = '同步器永不写入；必须由 Unity Package Manager 重新生成'
        }
        schemaVersion = 1
        sdkGraphSha256 = [string]$lockInfo.Lock.sdkGraphSha256
        selectionId = [string]$lockInfo.Lock.selectionId
        target = [string]$lockInfo.Lock.target
    }

    $reservedPaths = @($manifestFullPath, $packagesLockFullPath)
    foreach ($output in @($PlanOutputPath, $ManifestFragmentOutputPath, $CompositionFragmentOutputPath))
    {
        if (-not [string]::IsNullOrWhiteSpace($output) -and [System.IO.Path]::GetFullPath($output) -cin $reservedPaths)
        {
            Throw-SdkToolingError -Code 'SDK_OUTPUT_PATH' -Message '计划或片段输出不得覆盖 manifest/packages-lock。'
        }
    }

    if (-not [string]::IsNullOrWhiteSpace($ManifestFragmentOutputPath))
    {
        Write-AtomicBytes -Path $ManifestFragmentOutputPath -Bytes (Get-CanonicalJsonBytes -Value $manifestFragment)
    }
    if (-not [string]::IsNullOrWhiteSpace($CompositionFragmentOutputPath))
    {
        Write-AtomicBytes -Path $CompositionFragmentOutputPath -Bytes (Get-CanonicalJsonBytes -Value $compositionFragment)
    }

    if ($Apply)
    {
        if ($ExpectedManifestSha256 -cne $state.Record.Sha256)
        {
            Throw-SdkToolingError -Code 'SDK_MANIFEST_CAS_MISMATCH' -Message "manifest CAS 不匹配；期望参数 $ExpectedManifestSha256，实际 $($state.Record.Sha256)。"
        }

        $casLockPath = "$manifestFullPath.sdk-sync.lock"
        $casLockStream = $null
        $casLockOwned = $false
        try
        {
            try
            {
                $casLockStream = [System.IO.File]::Open($casLockPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
                $casLockOwned = $true
            }
            catch [System.IO.IOException]
            {
                Throw-SdkToolingError -Code 'SDK_MANIFEST_CAS_BUSY' -Message "manifest 同步锁已存在：$casLockPath"
            }

            $currentSha256 = Get-FileSha256Hex -Path $manifestFullPath
            if ($currentSha256 -cne $ExpectedManifestSha256 -or $currentSha256 -cne $state.Record.Sha256)
            {
                Throw-SdkToolingError -Code 'SDK_MANIFEST_CAS_MISMATCH' -Message "manifest 在 Plan 后发生变化；期望 $ExpectedManifestSha256，实际 $currentSha256。"
            }
            if ($state.NextSha256 -cne $state.Record.Sha256)
            {
                Write-AtomicBytes -Path $manifestFullPath -Bytes $state.NextBytes
            }
            $appliedSha256 = Get-FileSha256Hex -Path $manifestFullPath
            if ($appliedSha256 -cne $state.NextSha256)
            {
                Throw-SdkToolingError -Code 'SDK_MANIFEST_APPLY_VERIFY' -Message 'manifest CAS Apply 后摘要复验失败。'
            }
        }
        finally
        {
            if ($null -ne $casLockStream)
            {
                $casLockStream.Dispose()
            }
            if ($casLockOwned -and (Test-Path -LiteralPath $casLockPath))
            {
                Remove-Item -LiteralPath $casLockPath -Force
            }
        }

        $packagesLockAfter = $null
        if (Test-Path -LiteralPath $packagesLockFullPath -PathType Leaf)
        {
            $packagesLockAfter = Get-FileSha256Hex -Path $packagesLockFullPath
        }
        if ($packagesLockAfter -cne $packagesLockBefore)
        {
            Throw-SdkToolingError -Code 'SDK_PACKAGES_LOCK_CHANGED' -Message '同步器未写 packages-lock，但检测到其在 Apply 期间被外部修改。'
        }
        $plan.mode = 'applied'
        $plan.currentManifestSha256 = $state.NextSha256
    }

    if (-not [string]::IsNullOrWhiteSpace($PlanOutputPath))
    {
        Write-AtomicBytes -Path $PlanOutputPath -Bytes (Get-CanonicalJsonBytes -Value $plan)
    }
    ConvertTo-CanonicalJsonText -Value $plan
}
catch
{
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}

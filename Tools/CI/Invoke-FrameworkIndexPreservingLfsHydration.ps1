[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ProjectRoot,

    [Parameter(Mandatory = $true)]
    [string]$GitPath,

    [Parameter(Mandatory = $true)]
    [string]$GitLfsPath,

    [Parameter(Mandatory = $true)]
    [string]$SharedLfsStorage,

    [Parameter(Mandatory = $true)]
    [string]$ExpectedHead,

    [Parameter(Mandatory = $true)]
    [string]$FrozenRelativePath,

    [Parameter(Mandatory = $true)]
    [ValidateRange(1, [int]::MaxValue)]
    [int]$ExpectedPointerPathCount,

    [Parameter(Mandatory = $true)]
    [ValidateRange(1, [int]::MaxValue)]
    [int]$ExpectedUniqueOidCount,

    [Parameter(Mandatory = $true)]
    [ValidateRange(1, [long]::MaxValue)]
    [long]$ExpectedEntityByteCount,

    [switch]$PreflightOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

try {
    $project = [IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\', '/')
    $expectedScriptRoot = [IO.Path]::Combine($project, 'Tools', 'CI')
    if ([IO.Path]::GetFullPath($PSScriptRoot).TrimEnd('\', '/') -cne
        $expectedScriptRoot) {
        throw "正式入口必须从 ProjectRoot 的 Tools/CI 执行：$PSScriptRoot。"
    }
    $implementationPath = [IO.Path]::Combine(
        $PSScriptRoot,
        'FrameworkIndexPreservingLfsHydration.ps1')
    if (-not [IO.File]::Exists($implementationPath)) {
        throw "共享实现不存在：$implementationPath。"
    }
    . $implementationPath

    $coreArguments = @{
        ProjectRoot = $ProjectRoot
        GitPath = $GitPath
        GitLfsPath = $GitLfsPath
        SharedLfsStorage = $SharedLfsStorage
        ExpectedHead = $ExpectedHead
        FrozenRelativePath = $FrozenRelativePath
        ExpectedPointerPathCount = $ExpectedPointerPathCount
        ExpectedUniqueOidCount = $ExpectedUniqueOidCount
        ExpectedEntityByteCount = $ExpectedEntityByteCount
        PreflightOnly = $PreflightOnly
    }
    $result = Invoke-FrameworkIndexPreservingLfsHydrationCore @coreArguments

    if ($result.Mode -ceq 'Preflight') {
        $control = $result.Context.ControlIdentity
        Write-Output (
            '[FRAMEWORK_INDEX_PRESERVING_LFS_PREFLIGHT_READY] ' +
            "pointerPaths=$($result.PointerPathCount);" +
            "uniqueOids=$($result.UniqueOidCount);" +
            "entityBytes=$($result.EntityByteCount);" +
            "smudge=$($result.SmudgeCount);" +
            "staging=$($result.StagingCount);" +
            "replacements=$($result.ReplacementCount);" +
            "rollbacks=$($result.RollbackCount);" +
            "indexLocks=$($result.IndexLockCount);" +
            "workingReads=$($result.WorkingReadCount);" +
            "helper=$($result.Context.HelperCount);" +
            "frozenTreeSkips=$($result.FrozenTreeSkips);" +
            "frozenContentAccess=$($result.FrozenContentAccess);" +
            "indexLength=$($control.Index.Length);" +
            "indexMtimeUtcTicks=$($control.Index.LastWriteTimeUtcTicks);" +
            "indexSha256=$($control.Index.Sha256);" +
            "configLength=$($control.Config.Length);" +
            "configMtimeUtcTicks=$($control.Config.LastWriteTimeUtcTicks);" +
            "configSha256=$($control.Config.Sha256);" +
            "hooksCount=$($control.Hooks.Count);" +
            "hooksLength=$($control.Hooks.Length);" +
            "hooksSha256=$($control.Hooks.ManifestSha256);" +
            "indexLock=0;tempCleaned=$($result.TempCleaned)")
    }
    elseif ($result.Mode -ceq 'Hydration') {
        $before = $result.ControlBefore
        $after = $result.ControlAfter
        Write-Output (
            '[FRAMEWORK_INDEX_PRESERVING_LFS_HYDRATION_READY] ' +
            "pointerPaths=$($result.PointerPathCount);" +
            "uniqueOids=$($result.UniqueOidCount);" +
            "entityBytes=$($result.EntityByteCount);" +
            "sharedObjects=$($result.SharedObjectCount);" +
            "smudge=$($result.SmudgeCount);" +
            "staging=$($result.StagingCount);" +
            "replacements=$($result.ReplacementCount);" +
            "rollbacks=$($result.RollbackCount);" +
            "remainingPointers=$($result.RemainingPointerCount);" +
            "indexLocks=$($result.IndexLockCount);" +
            "workingReads=$($result.WorkingReadCount);" +
            "helperBefore=$($result.HelperBefore);" +
            "helperAfter=$($result.HelperAfter);" +
            "frozenTreeSkips=$($result.FrozenTreeSkips);" +
            "frozenContentAccess=$($result.FrozenContentAccess);" +
            "indexBeforeLength=$($before.Index.Length);" +
            "indexBeforeMtimeUtcTicks=$($before.Index.LastWriteTimeUtcTicks);" +
            "indexBeforeSha256=$($before.Index.Sha256);" +
            "indexAfterLength=$($after.Index.Length);" +
            "indexAfterMtimeUtcTicks=$($after.Index.LastWriteTimeUtcTicks);" +
            "indexAfterSha256=$($after.Index.Sha256);" +
            "configBeforeLength=$($before.Config.Length);" +
            "configBeforeMtimeUtcTicks=$($before.Config.LastWriteTimeUtcTicks);" +
            "configBeforeSha256=$($before.Config.Sha256);" +
            "configAfterLength=$($after.Config.Length);" +
            "configAfterMtimeUtcTicks=$($after.Config.LastWriteTimeUtcTicks);" +
            "configAfterSha256=$($after.Config.Sha256);" +
            "hooksBeforeCount=$($before.Hooks.Count);" +
            "hooksBeforeLength=$($before.Hooks.Length);" +
            "hooksBeforeSha256=$($before.Hooks.ManifestSha256);" +
            "hooksAfterCount=$($after.Hooks.Count);" +
            "hooksAfterLength=$($after.Hooks.Length);" +
            "hooksAfterSha256=$($after.Hooks.ManifestSha256);" +
            "indexLock=0;tempCleaned=$($result.TempCleaned)")
    }
    else {
        throw "共享实现返回未知模式：$($result.Mode)。"
    }
}
catch {
    $state = if ($_.Exception.Data.Contains(
            'FrameworkHydrationFailureState')) {
        [string]$_.Exception.Data['FrameworkHydrationFailureState']
    }
    else {
        '未修改'
    }
    $preserveTemp = if ($_.Exception.Data.Contains(
            'FrameworkHydrationPreserveTemp')) {
        [bool]$_.Exception.Data['FrameworkHydrationPreserveTemp']
    }
    else {
        $false
    }
    $taskRoot = if ($_.Exception.Data.Contains(
            'FrameworkHydrationTaskRoot')) {
        [string]$_.Exception.Data['FrameworkHydrationTaskRoot']
    }
    else {
        ''
    }
    [Console]::Error.WriteLine(
        "[FRAMEWORK_INDEX_PRESERVING_LFS_FAILURE] state=$state;tempRetained=$([int]$preserveTemp);taskRoot=$taskRoot;message=$($_.Exception.Message)")
    exit 1
}

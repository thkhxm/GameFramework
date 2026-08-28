[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot 'FrameworkTrackedFileTransaction.ps1')

$temporaryBase = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\', '/')
$temporaryRoot = [IO.Path]::GetFullPath((Join-Path `
        $temporaryBase `
        "tgf-tracked-transaction-$([Guid]::NewGuid().ToString('N'))"))
$temporaryPrefix = $temporaryBase + [IO.Path]::DirectorySeparatorChar
if (-not $temporaryRoot.StartsWith($temporaryPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "事务测试临时目录越出系统临时根目录：$temporaryRoot。"
}

New-Item -ItemType Directory -Path $temporaryRoot -Force | Out-Null
try {
    & git -C $temporaryRoot init --quiet
    if ($LASTEXITCODE -ne 0) {
        throw '无法初始化事务测试 Git 仓库。'
    }
    & git -C $temporaryRoot config core.autocrlf false
    if ($LASTEXITCODE -ne 0) {
        throw '无法固定事务测试仓库的换行策略。'
    }

    $excludedRelativePath = 'Assets/TextMesh Pro/Fonts/LiberationSans.ttf'
    $paths = @(
        '.gitignore',
        'Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json',
        'Assets/StreamingAssets/tgf/BuildManifest.json',
        'Assets/Game/Content/CodePackage/code.bytes',
        'Assets/HybridCLRGenerate/cache.bin',
        'Assets/Settings/Build Profiles/development.asset',
        $excludedRelativePath,
        'ProjectSettings/ProjectSettings.asset'
    )
    foreach ($relativePath in $paths) {
        $path = Join-Path $temporaryRoot $relativePath
        New-Item -ItemType Directory -Path (Split-Path -Parent $path) -Force | Out-Null
        $bytes = if ($relativePath -eq '.gitignore') {
            [Text.UTF8Encoding]::new($false).GetBytes("/Artifacts/`n")
        }
        else {
            [byte[]](0, 1, 2, 3, 255, $relativePath.Length)
        }
        [IO.File]::WriteAllBytes($path, $bytes)
    }

    & git -C $temporaryRoot add -- $paths
    if ($LASTEXITCODE -ne 0) {
        throw '无法把事务测试文件加入 Git 索引。'
    }

    $beforeHashes = @{}
    foreach ($relativePath in $paths) {
        $beforeHashes[$relativePath] = (Get-FileHash `
                -LiteralPath (Join-Path $temporaryRoot $relativePath) `
                -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $excludedOriginalBytes = [IO.File]::ReadAllBytes(
        (Join-Path $temporaryRoot $excludedRelativePath))

    $snapshotRoot = Join-Path $temporaryRoot "Artifacts/CITransactions/$([Guid]::NewGuid().ToString('N'))"
    $transaction = New-FrameworkTrackedFileTransaction `
        -ProjectRoot $temporaryRoot `
        -SnapshotRoot $snapshotRoot `
        -ExcludedRelativePaths @($excludedRelativePath)
    if ($null -eq $transaction) {
        throw '事务测试未取得快照对象。'
    }
    if (@($transaction.entries.path) -contains $excludedRelativePath -or
        @($transaction.excludedEntries).Count -ne 1 -or
        [string]$transaction.excludedEntries[0].path -cne $excludedRelativePath) {
        throw '事务测试未把冻结路径精确移出自动恢复集合。'
    }

    [IO.File]::WriteAllBytes(
        (Join-Path $temporaryRoot 'Assets/StreamingAssets/tgf/BuildManifest.json'),
        [byte[]](9, 8, 7, 6))
    [IO.File]::WriteAllBytes(
        (Join-Path $temporaryRoot 'ProjectSettings/ProjectSettings.asset'),
        [byte[]](5, 4, 3, 2, 1))
    Remove-Item `
        -LiteralPath (Join-Path $temporaryRoot 'Assets/Game/Content/CodePackage/code.bytes') `
        -Force
    [IO.File]::WriteAllText(
        (Join-Path $temporaryRoot 'unexpected-untracked.txt'),
        '事务只能恢复受跟踪文件，最终工作区门禁必须拒绝额外文件。',
        [Text.UTF8Encoding]::new($false))

    $changes = @(Get-FrameworkTrackedFileTransactionChanges -Transaction $transaction)
    if ($changes.Count -ne 3 -or
        @($changes.path) -notcontains 'Assets/StreamingAssets/tgf/BuildManifest.json' -or
        @($changes.path) -notcontains 'ProjectSettings/ProjectSettings.asset' -or
        @($changes.path) -notcontains 'Assets/Game/Content/CodePackage/code.bytes') {
        throw "事务变更审计未精确识别三处漂移：$($changes | ConvertTo-Json -Depth 5)。"
    }

    Restore-FrameworkTrackedFileTransaction -Transaction $transaction
    foreach ($relativePath in $paths) {
        $actualHash = (Get-FileHash `
                -LiteralPath (Join-Path $temporaryRoot $relativePath) `
                -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actualHash -cne [string]$beforeHashes[$relativePath]) {
            throw "事务恢复后文件摘要不匹配：$relativePath。"
        }
    }

    if (Test-Path -LiteralPath $snapshotRoot) {
        throw '事务恢复成功后未清理已经完成使命的临时快照。'
    }

    $excludedSnapshotRoot = Join-Path `
        $temporaryRoot `
        "Artifacts/CITransactions/$([Guid]::NewGuid().ToString('N'))"
    $excludedTransaction = New-FrameworkTrackedFileTransaction `
        -ProjectRoot $temporaryRoot `
        -SnapshotRoot $excludedSnapshotRoot `
        -ExcludedRelativePaths @($excludedRelativePath)
    $excludedPath = Join-Path $temporaryRoot $excludedRelativePath
    [IO.File]::WriteAllBytes($excludedPath, [byte[]](99, 98, 97, 96))
    $excludedChanges = @(Get-FrameworkTrackedFileTransactionChanges `
            -Transaction $excludedTransaction)
    if ($excludedChanges.Count -ne 1 -or
        [string]$excludedChanges[0].path -cne $excludedRelativePath -or
        -not [bool]$excludedChanges[0].excluded) {
        throw '事务变更审计未精确标记排除路径漂移。'
    }

    $excludedRestoreFailure = $null
    try {
        Restore-FrameworkTrackedFileTransaction -Transaction $excludedTransaction
    }
    catch {
        $excludedRestoreFailure = $_
    }
    if ($null -eq $excludedRestoreFailure -or
        $excludedRestoreFailure.Exception.Message -notmatch '拒绝自动还原') {
        throw '事务未对排除路径漂移执行 fail closed。'
    }
    $excludedChangedHash = (Get-FileHash -LiteralPath $excludedPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($excludedChangedHash -ceq [string]$beforeHashes[$excludedRelativePath]) {
        throw '事务错误地覆盖或还原了排除路径。'
    }

    [IO.File]::WriteAllBytes($excludedPath, $excludedOriginalBytes)
    Restore-FrameworkTrackedFileTransaction -Transaction $excludedTransaction
    if (Test-Path -LiteralPath $excludedSnapshotRoot) {
        throw '排除路径恢复测试结束后未清理事务快照。'
    }
    if (-not (Test-Path -LiteralPath (Join-Path $temporaryRoot 'unexpected-untracked.txt') -PathType Leaf)) {
        throw '事务不应删除不在原始受跟踪文件集合中的文件。'
    }

    $status = @(& git -C $temporaryRoot status --porcelain=v1 --untracked-files=all)
    if ($LASTEXITCODE -ne 0 -or
        ($status -join [Environment]::NewLine) -notmatch '\?\? unexpected-untracked\.txt') {
        throw '事务完成后最终 Git 门禁没有保留并暴露额外未跟踪文件。'
    }

    Write-Output '[FRAMEWORK_TRACKED_TRANSACTION_TEST_READY] 原始字节、删除恢复、排除路径只审计不还原、摘要复核与额外文件暴露均通过。'
}
finally {
    if (Test-Path -LiteralPath $temporaryRoot -PathType Container) {
        $resolvedTemporaryRoot = [IO.Path]::GetFullPath($temporaryRoot)
        if (-not $resolvedTemporaryRoot.StartsWith(
                $temporaryPrefix,
                [StringComparison]::OrdinalIgnoreCase)) {
            throw "拒绝清理越出系统临时根目录的事务测试目录：$resolvedTemporaryRoot。"
        }

        Remove-Item -LiteralPath $resolvedTemporaryRoot -Recurse -Force
    }
}

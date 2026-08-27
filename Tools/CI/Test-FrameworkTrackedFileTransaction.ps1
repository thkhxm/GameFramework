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

    $paths = @(
        '.gitignore',
        'Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json',
        'Assets/StreamingAssets/tgf/BuildManifest.json',
        'Assets/Game/Content/CodePackage/code.bytes',
        'Assets/HybridCLRGenerate/cache.bin',
        'Assets/Settings/Build Profiles/development.asset',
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

    $snapshotRoot = Join-Path $temporaryRoot "Artifacts/CITransactions/$([Guid]::NewGuid().ToString('N'))"
    $transaction = New-FrameworkTrackedFileTransaction `
        -ProjectRoot $temporaryRoot `
        -SnapshotRoot $snapshotRoot
    if ($null -eq $transaction) {
        throw '事务测试未取得快照对象。'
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
    if (-not (Test-Path -LiteralPath (Join-Path $temporaryRoot 'unexpected-untracked.txt') -PathType Leaf)) {
        throw '事务不应删除不在原始受跟踪文件集合中的文件。'
    }

    $status = @(& git -C $temporaryRoot status --porcelain=v1 --untracked-files=all)
    if ($LASTEXITCODE -ne 0 -or
        ($status -join [Environment]::NewLine) -notmatch '\?\? unexpected-untracked\.txt') {
        throw '事务完成后最终 Git 门禁没有保留并暴露额外未跟踪文件。'
    }

    Write-Output '[FRAMEWORK_TRACKED_TRANSACTION_TEST_READY] 原始字节、删除恢复、摘要复核与额外文件暴露均通过。'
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

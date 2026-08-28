[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot 'FrameworkPathContracts.ps1')
. (Join-Path $PSScriptRoot 'FrameworkTrackedFileTransaction.ps1')

function Assert-GitStatusContractRejected {
    param(
        [Parameter(Mandatory = $true)]
        [scriptblock]$Action,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $failure = $null
    try {
        & $Action | Out-Null
    }
    catch {
        $failure = $_
    }
    if ($null -eq $failure) {
        throw "Git 状态合同错误接受无效输入：$Description。"
    }
}

function Get-TemporaryGitIndexIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepositoryRoot
    )

    $indexPath = Join-Path $RepositoryRoot '.git\index'
    if (-not (Test-Path -LiteralPath $indexPath -PathType Leaf)) {
        throw "事务测试临时仓库缺少真实 index：$indexPath。"
    }
    $indexItem = Get-Item -LiteralPath $indexPath -Force
    return [pscustomobject]@{
        length = [long]$indexItem.Length
        lastWriteTimeUtcTicks = [long]$indexItem.LastWriteTimeUtc.Ticks
        lastWriteTimeUtc = $indexItem.LastWriteTimeUtc.ToString('O')
        sha256 = (Get-FileHash `
                -LiteralPath $indexItem.FullName `
                -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

function Assert-TemporaryGitIndexIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Expected,

        [Parameter(Mandatory = $true)]
        [string]$RepositoryRoot,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $actual = Get-TemporaryGitIndexIdentity -RepositoryRoot $RepositoryRoot
    if ([long]$actual.length -ne [long]$Expected.length -or
        [long]$actual.lastWriteTimeUtcTicks -ne [long]$Expected.lastWriteTimeUtcTicks -or
        [string]$actual.sha256 -cne [string]$Expected.sha256) {
        throw (
            "$Description 改变了临时仓库真实 index 身份；" +
            "期望 length=$($Expected.length),mtime=$($Expected.lastWriteTimeUtc),sha256=$($Expected.sha256)；" +
            "实际 length=$($actual.length),mtime=$($actual.lastWriteTimeUtc),sha256=$($actual.sha256)。")
    }
}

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
    & git -C $temporaryRoot config user.name 'Framework 事务合同测试'
    if ($LASTEXITCODE -ne 0) {
        throw '无法配置事务测试仓库的提交用户名。'
    }
    & git -C $temporaryRoot config user.email 'framework-transaction-test@example.invalid'
    if ($LASTEXITCODE -ne 0) {
        throw '无法配置事务测试仓库的提交邮箱。'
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
    & git -C $temporaryRoot commit --quiet -m '建立事务测试基线'
    if ($LASTEXITCODE -ne 0) {
        throw '无法提交事务测试基线。'
    }
    $indexIdentity = Get-TemporaryGitIndexIdentity -RepositoryRoot $temporaryRoot

    $beforeHashes = @{}
    foreach ($relativePath in $paths) {
        $beforeHashes[$relativePath] = (Get-FileHash `
                -LiteralPath (Join-Path $temporaryRoot $relativePath) `
                -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    $excludedOriginalBytes = [IO.File]::ReadAllBytes(
        (Join-Path $temporaryRoot $excludedRelativePath))

    $frozenRelativePaths = @(Get-FrameworkFrozenGitStatusExcludedRelativePaths)
    if ($frozenRelativePaths.Count -ne 1 -or
        [string]$frozenRelativePaths[0] -cne $excludedRelativePath) {
        throw '共享冻结路径合同没有返回唯一规范相对路径。'
    }

    Assert-GitStatusContractRejected `
        -Description '空根目录' `
        -Action {
            Get-FrameworkGitStatus `
                -ProjectRoot '' `
                -UntrackedFiles all `
                -ExcludedRelativePaths $frozenRelativePaths
        }
    Assert-GitStatusContractRejected `
        -Description '不存在的根目录' `
        -Action {
            Get-FrameworkGitStatus `
                -ProjectRoot (Join-Path $temporaryRoot 'missing-root') `
                -UntrackedFiles all `
                -ExcludedRelativePaths $frozenRelativePaths
        }
    $invalidGitRoot = Join-Path $temporaryRoot 'invalid-git-root'
    New-Item -ItemType Directory -Path $invalidGitRoot -Force | Out-Null
    try {
        & git -C $invalidGitRoot init --quiet
        if ($LASTEXITCODE -ne 0) {
            throw '无法初始化 Git 非零退出码负例仓库。'
        }
        [IO.File]::WriteAllBytes(
            (Join-Path $invalidGitRoot '.git\index'),
            [byte[]](1, 2, 3, 4))
        Assert-GitStatusContractRejected `
            -Description 'Git 进程非零退出码' `
            -Action {
                Get-FrameworkGitStatus `
                    -ProjectRoot $invalidGitRoot `
                    -UntrackedFiles all `
                    -ExcludedRelativePaths $frozenRelativePaths
            }
    }
    finally {
        Remove-Item -LiteralPath $invalidGitRoot -Recurse -Force
    }
    Assert-GitStatusContractRejected `
        -Description '空排除路径' `
        -Action {
            Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths @('')
        }
    Assert-GitStatusContractRejected `
        -Description '绝对排除路径' `
        -Action {
            Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths @((Join-Path $temporaryRoot $excludedRelativePath))
        }
    Assert-GitStatusContractRejected `
        -Description '父目录排除路径' `
        -Action {
            Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths @('../escape.txt')
        }
    Assert-GitStatusContractRejected `
        -Description '重复排除路径' `
        -Action {
            Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths @($excludedRelativePath, $excludedRelativePath)
        }

    $snapshotRoot = Join-Path $temporaryRoot "Artifacts/CITransactions/$([Guid]::NewGuid().ToString('N'))"
    $excludedPath = Join-Path $temporaryRoot $excludedRelativePath
    [IO.File]::WriteAllBytes($excludedPath, [byte[]](99, 98, 97, 96))
    $excludedChangedHash = (Get-FileHash `
            -LiteralPath $excludedPath `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    $excludedLock = [IO.FileStream]::new(
        $excludedPath,
        [IO.FileMode]::Open,
        [IO.FileAccess]::Read,
        [IO.FileShare]::None)
    try {
        $previousGitDirectory = [Environment]::GetEnvironmentVariable(
            'GIT_DIR',
            [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable(
            'GIT_DIR',
            (Join-Path $temporaryRoot 'inherited-git-directory-must-not-be-used'),
            [EnvironmentVariableTarget]::Process)
        try {
            $parentGitEnvironmentBefore = @{}
            Get-ChildItem Env: | Where-Object {
                $_.Name.StartsWith('GIT_', [StringComparison]::OrdinalIgnoreCase)
            } | ForEach-Object {
                $parentGitEnvironmentBefore[$_.Name] = $_.Value
            }
            $statusWithOnlyFrozenChange = @(Get-FrameworkGitStatus `
                    -ProjectRoot $temporaryRoot `
                    -UntrackedFiles all `
                    -ExcludedRelativePaths $frozenRelativePaths)
            $parentGitEnvironmentAfter = @{}
            Get-ChildItem Env: | Where-Object {
                $_.Name.StartsWith('GIT_', [StringComparison]::OrdinalIgnoreCase)
            } | ForEach-Object {
                $parentGitEnvironmentAfter[$_.Name] = $_.Value
            }
            if (($parentGitEnvironmentBefore | ConvertTo-Json -Compress) -cne
                ($parentGitEnvironmentAfter | ConvertTo-Json -Compress)) {
                throw '共享 Git 状态函数改变了父进程 Git 环境。'
            }
        }
        finally {
            if ($null -eq $previousGitDirectory) {
                Remove-Item Env:GIT_DIR -ErrorAction SilentlyContinue
            }
            else {
                [Environment]::SetEnvironmentVariable(
                    'GIT_DIR',
                    $previousGitDirectory,
                    [EnvironmentVariableTarget]::Process)
            }
        }
        if ($statusWithOnlyFrozenChange.Count -ne 0) {
            throw "精确 Git 状态合同未只排除冻结路径：$($statusWithOnlyFrozenChange -join '；')。"
        }
        Assert-TemporaryGitIndexIdentity `
            -Expected $indexIdentity `
            -RepositoryRoot $temporaryRoot `
            -Description '仅冻结路径变化时的共享 Git 状态调用'

        $transaction = New-FrameworkTrackedFileTransaction `
            -ProjectRoot $temporaryRoot `
            -SnapshotRoot $snapshotRoot `
            -ExcludedRelativePaths $frozenRelativePaths
        if ($null -eq $transaction) {
            throw '事务测试未取得快照对象。'
        }
        Assert-TemporaryGitIndexIdentity `
            -Expected $indexIdentity `
            -RepositoryRoot $temporaryRoot `
            -Description '受跟踪文件事务建立'
        if (@($transaction.entries.path) -contains $excludedRelativePath -or
            @($transaction.excludedEntries).Count -ne 1 -or
            [string]$transaction.excludedEntries[0].path -cne $excludedRelativePath -or
            -not [bool]$transaction.excludedEntries[0].excluded) {
            throw '事务测试未把冻结路径精确移出读取、快照与恢复集合。'
        }
        $excludedPropertyNames = @($transaction.excludedEntries[0].PSObject.Properties.Name |
            Sort-Object)
        if (($excludedPropertyNames -join ',') -cne 'excluded,path') {
            throw "事务排除身份包含不允许的文件状态字段：$($excludedPropertyNames -join ',')。"
        }
        $baseline = Get-Content `
            -LiteralPath (Join-Path $snapshotRoot 'transaction-baseline.json') `
            -Raw `
            -Encoding UTF8 |
            ConvertFrom-Json -Depth 8
        if ([int]$baseline.excludedTrackedFileCount -ne 1 -or
            @($baseline.excludedPaths).Count -ne 1 -or
            [string]$baseline.excludedPaths[0] -cne $excludedRelativePath -or
            @($baseline.files.path) -contains $excludedRelativePath) {
            throw '事务 baseline 未仅保留冻结路径计数与规范相对路径。'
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

        $statusWithOtherChanges = @(Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $frozenRelativePaths)
        $statusText = $statusWithOtherChanges -join [Environment]::NewLine
        if ($statusText -match 'LiberationSans\.ttf' -or
            $statusText -notmatch 'ProjectSettings/ProjectSettings\.asset' -or
            $statusText -notmatch '\?\? unexpected-untracked\.txt') {
            throw "精确 Git 状态合同未暴露非排除跟踪变化和额外未跟踪文件：$statusText。"
        }
        Assert-TemporaryGitIndexIdentity `
            -Expected $indexIdentity `
            -RepositoryRoot $temporaryRoot `
            -Description '存在其他变化时的共享 Git 状态调用'

        $normalStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles normal `
                -ExcludedRelativePaths $frozenRelativePaths)
        $normalStatusText = $normalStatus -join [Environment]::NewLine
        if ($normalStatusText -match 'LiberationSans\.ttf' -or
            $normalStatusText -notmatch 'ProjectSettings/ProjectSettings\.asset' -or
            $normalStatusText -notmatch '\?\? unexpected-untracked\.txt') {
            throw "默认未跟踪语义没有同时暴露普通跟踪变化和额外文件：$normalStatusText。"
        }
        Assert-TemporaryGitIndexIdentity `
            -Expected $indexIdentity `
            -RepositoryRoot $temporaryRoot `
            -Description '默认未跟踪语义的共享 Git 状态调用'

        $trackedOnlyStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles no `
                -ExcludedRelativePaths $frozenRelativePaths)
        $trackedOnlyStatusText = $trackedOnlyStatus -join [Environment]::NewLine
        if ($trackedOnlyStatusText -match 'LiberationSans\.ttf' -or
            $trackedOnlyStatusText -notmatch 'ProjectSettings/ProjectSettings\.asset' -or
            $trackedOnlyStatusText -match 'unexpected-untracked\.txt') {
            throw "仅跟踪语义没有拒绝普通跟踪变化或错误暴露未跟踪文件：$trackedOnlyStatusText。"
        }
        Assert-TemporaryGitIndexIdentity `
            -Expected $indexIdentity `
            -RepositoryRoot $temporaryRoot `
            -Description '仅跟踪语义的共享 Git 状态调用'

        $changes = @(Get-FrameworkTrackedFileTransactionChanges -Transaction $transaction)
        if ($changes.Count -ne 3 -or
            @($changes.path) -notcontains 'Assets/StreamingAssets/tgf/BuildManifest.json' -or
            @($changes.path) -notcontains 'ProjectSettings/ProjectSettings.asset' -or
            @($changes.path) -notcontains 'Assets/Game/Content/CodePackage/code.bytes' -or
            @($changes | Where-Object excluded).Count -ne 0) {
            throw "事务变更审计未精确识别三处普通路径漂移：$($changes | ConvertTo-Json -Depth 5)。"
        }
        Assert-TemporaryGitIndexIdentity `
            -Expected $indexIdentity `
            -RepositoryRoot $temporaryRoot `
            -Description '受跟踪文件事务变更审计'

        Restore-FrameworkTrackedFileTransaction -Transaction $transaction
        Assert-TemporaryGitIndexIdentity `
            -Expected $indexIdentity `
            -RepositoryRoot $temporaryRoot `
            -Description '受跟踪文件事务恢复'
        foreach ($relativePath in @($paths | Where-Object { $_ -cne $excludedRelativePath })) {
            $actualHash = (Get-FileHash `
                    -LiteralPath (Join-Path $temporaryRoot $relativePath) `
                    -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($actualHash -cne [string]$beforeHashes[$relativePath]) {
                throw "事务恢复后普通文件摘要不匹配：$relativePath。"
            }
        }

        if (Test-Path -LiteralPath $snapshotRoot) {
            throw '事务恢复成功后未清理已经完成使命的临时快照。'
        }
        if (-not (Test-Path -LiteralPath (Join-Path $temporaryRoot 'unexpected-untracked.txt') -PathType Leaf)) {
            throw '事务不应删除不在原始受跟踪文件集合中的文件。'
        }

        $statusAfterRestore = @(Get-FrameworkGitStatus `
                -ProjectRoot $temporaryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $frozenRelativePaths)
        $statusAfterRestoreText = $statusAfterRestore -join [Environment]::NewLine
        if ($statusAfterRestore.Count -ne 1 -or
            $statusAfterRestoreText -notmatch '\?\? unexpected-untracked\.txt' -or
            $statusAfterRestoreText -match 'LiberationSans\.ttf') {
            throw "事务恢复后的精确 Git 状态不符合合同：$statusAfterRestoreText。"
        }
    }
    finally {
        $excludedLock.Dispose()
    }

    $excludedActualChangedHash = (Get-FileHash `
            -LiteralPath $excludedPath `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($excludedActualChangedHash -cne $excludedChangedHash -or
        $excludedActualChangedHash -ceq [string]$beforeHashes[$excludedRelativePath]) {
        throw '事务错误地读取后改写或还原了冻结排除路径。'
    }

    [IO.File]::WriteAllBytes($excludedPath, $excludedOriginalBytes)
    $status = @(Get-FrameworkGitStatus `
            -ProjectRoot $temporaryRoot `
            -UntrackedFiles all `
            -ExcludedRelativePaths $frozenRelativePaths)
    if ($status.Count -ne 1 -or
        ($status -join [Environment]::NewLine) -notmatch '\?\? unexpected-untracked\.txt') {
        throw '事务完成后最终 Git 门禁没有保留并暴露额外未跟踪文件。'
    }

    Write-Output (
        '[FRAMEWORK_TRACKED_TRANSACTION_TEST_READY] ' +
        '原始字节、删除恢复、冻结排除路径全程 no-read、精确 Git 状态、额外文件暴露与临时真实 index 身份不变均通过；' +
        "indexLength=$($indexIdentity.length) indexMtimeUtc=$($indexIdentity.lastWriteTimeUtc) indexSha256=$($indexIdentity.sha256)。")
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

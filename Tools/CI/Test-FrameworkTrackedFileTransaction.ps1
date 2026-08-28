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

function Get-TemporaryGitRepositoryControlIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RepositoryRoot
    )

    $configPath = Join-Path $RepositoryRoot '.git\config'
    if (-not (Test-Path -LiteralPath $configPath -PathType Leaf)) {
        throw "LFS clean 合同临时仓库缺少 config：$configPath。"
    }
    $configItem = Get-Item -LiteralPath $configPath -Force

    $hooksRoot = Join-Path $RepositoryRoot '.git\hooks'
    $hookFiles = @(Get-ChildItem -LiteralPath $hooksRoot -File -Recurse -Force |
        Sort-Object FullName)
    $hookManifestBuilder = [Text.StringBuilder]::new()
    $hookTotalBytes = [long]0
    foreach ($hookFile in $hookFiles) {
        $hookRelativePath = [IO.Path]::GetRelativePath(
            $hooksRoot,
            $hookFile.FullName).Replace('\', '/')
        $hookSha256 = (Get-FileHash `
                -LiteralPath $hookFile.FullName `
                -Algorithm SHA256).Hash.ToLowerInvariant()
        [void]$hookManifestBuilder.Append($hookRelativePath)
        [void]$hookManifestBuilder.Append('|')
        [void]$hookManifestBuilder.Append([string]$hookFile.Length)
        [void]$hookManifestBuilder.Append('|')
        [void]$hookManifestBuilder.Append($hookSha256)
        [void]$hookManifestBuilder.Append([char]10)
        $hookTotalBytes += [long]$hookFile.Length
    }
    $hookManifestBytes = [Text.UTF8Encoding]::new($false).GetBytes(
        $hookManifestBuilder.ToString())

    return [pscustomobject]@{
        index = Get-TemporaryGitIndexIdentity -RepositoryRoot $RepositoryRoot
        config = [pscustomobject]@{
            length = [long]$configItem.Length
            lastWriteTimeUtcTicks = [long]$configItem.LastWriteTimeUtc.Ticks
            lastWriteTimeUtc = $configItem.LastWriteTimeUtc.ToString('O')
            sha256 = (Get-FileHash `
                    -LiteralPath $configItem.FullName `
                    -Algorithm SHA256).Hash.ToLowerInvariant()
        }
        hooks = [pscustomobject]@{
            fileCount = $hookFiles.Count
            totalBytes = $hookTotalBytes
            manifestSha256 = [Convert]::ToHexString(
                [Security.Cryptography.SHA256]::HashData($hookManifestBytes)
            ).ToLowerInvariant()
        }
    }
}

function Assert-TemporaryGitRepositoryControlIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Expected,

        [Parameter(Mandatory = $true)]
        [string]$RepositoryRoot,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $actual = Get-TemporaryGitRepositoryControlIdentity -RepositoryRoot $RepositoryRoot
    if ([long]$actual.index.length -ne [long]$Expected.index.length -or
        [long]$actual.index.lastWriteTimeUtcTicks -ne [long]$Expected.index.lastWriteTimeUtcTicks -or
        [string]$actual.index.sha256 -cne [string]$Expected.index.sha256 -or
        [long]$actual.config.length -ne [long]$Expected.config.length -or
        [long]$actual.config.lastWriteTimeUtcTicks -ne [long]$Expected.config.lastWriteTimeUtcTicks -or
        [string]$actual.config.sha256 -cne [string]$Expected.config.sha256 -or
        [int]$actual.hooks.fileCount -ne [int]$Expected.hooks.fileCount -or
        [long]$actual.hooks.totalBytes -ne [long]$Expected.hooks.totalBytes -or
        [string]$actual.hooks.manifestSha256 -cne [string]$Expected.hooks.manifestSha256) {
        throw (
            "$Description 改变了临时仓库 index、config 或 hooks 身份；" +
            "期望=$($Expected | ConvertTo-Json -Compress -Depth 5)；" +
            "实际=$($actual | ConvertTo-Json -Compress -Depth 5)。")
    }
}

function Invoke-FrameworkGitLfsCleanContractTest {
    param(
        [Parameter(Mandatory = $true)]
        [string]$TemporaryBase,

        [Parameter(Mandatory = $true)]
        [string]$TemporaryPrefix,

        [Parameter(Mandatory = $true)]
        [string[]]$FrozenRelativePaths
    )

    $repositoryRoot = [IO.Path]::GetFullPath((Join-Path `
            $TemporaryBase `
            "tgf-lfs-clean-contract-$([Guid]::NewGuid().ToString('N'))"))
    if (-not $repositoryRoot.StartsWith(
            $TemporaryPrefix,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "LFS clean 合同临时目录越出系统临时根目录：$repositoryRoot。"
    }

    New-Item -ItemType Directory -Path $repositoryRoot -Force | Out-Null
    try {
        & git -C $repositoryRoot init --quiet
        if ($LASTEXITCODE -ne 0) {
            throw '无法初始化 LFS clean 合同临时仓库。'
        }
        foreach ($configuration in @(
                @('core.autocrlf', 'false'),
                @('core.quotePath', 'true'),
                @('user.name', 'Framework LFS clean 合同测试'),
                @('user.email', 'framework-lfs-clean-test@example.invalid'),
                @('filter.lfs.process', ''),
                @('filter.lfs.clean', ''),
                @('filter.lfs.smudge', ''),
                @('filter.lfs.required', 'false'))) {
            & git -C $repositoryRoot config --local $configuration[0] $configuration[1]
            if ($LASTEXITCODE -ne 0) {
                throw "无法配置 LFS clean 合同临时仓库：$($configuration[0])。"
            }
        }

        $lfsRelativePath = 'Assets/LFS/带 空格的实体.bin'
        $nonLfsRelativePath = 'Assets/Plain/non-lfs.txt'
        $deletedRelativePath = 'Assets/Plain/deleted.txt'
        $renameSourceRelativePath = 'Assets/Rename/source.txt'
        $renameTargetRelativePath = 'Assets/Rename/重命名 目标.txt'
        $untrackedRelativePath = 'Assets/Plain/untracked.txt'
        $attributesRelativePath = '.gitattributes'
        $baselinePaths = @(
            $attributesRelativePath,
            $lfsRelativePath,
            $nonLfsRelativePath,
            $deletedRelativePath,
            $renameSourceRelativePath
        )
        foreach ($relativePath in $baselinePaths) {
            $fullPath = Join-Path $repositoryRoot $relativePath
            $parentPath = [IO.Path]::GetDirectoryName([IO.Path]::GetFullPath($fullPath))
            [void][IO.Directory]::CreateDirectory($parentPath)
        }

        $entityBytes = [byte[]](0, 1, 2, 3, 4, 5, 10, 13, 128, 255)
        $entitySha256 = [Convert]::ToHexString(
            [Security.Cryptography.SHA256]::HashData($entityBytes)
        ).ToLowerInvariant()
        $pointerText = (
            "version https://git-lfs.github.com/spec/v1`n" +
            "oid sha256:$entitySha256`n" +
            "size $($entityBytes.Length)`n")
        $pointerBytes = [Text.UTF8Encoding]::new($false).GetBytes($pointerText)

        [IO.File]::WriteAllText(
            (Join-Path $repositoryRoot $attributesRelativePath),
            "Assets/LFS/** filter=lfs diff=lfs merge=lfs -text`n",
            [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllBytes(
            (Join-Path $repositoryRoot $lfsRelativePath),
            $pointerBytes)
        [IO.File]::WriteAllText(
            (Join-Path $repositoryRoot $nonLfsRelativePath),
            "non-lfs-baseline`n",
            [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText(
            (Join-Path $repositoryRoot $deletedRelativePath),
            "delete-baseline`n",
            [Text.UTF8Encoding]::new($false))
        [IO.File]::WriteAllText(
            (Join-Path $repositoryRoot $renameSourceRelativePath),
            "rename-baseline`n",
            [Text.UTF8Encoding]::new($false))

        & git -C $repositoryRoot add -- $baselinePaths
        if ($LASTEXITCODE -ne 0) {
            throw '无法暂存 LFS clean 合同基线。'
        }
        & git -C $repositoryRoot commit --quiet -m '建立 LFS clean 合同基线'
        if ($LASTEXITCODE -ne 0) {
            throw '无法提交 LFS clean 合同基线。'
        }

        $blobHeaderBytes = [Text.UTF8Encoding]::new($false).GetBytes(
            "blob $($pointerBytes.Length)$([char]0)")
        $blobInputBytes = [byte[]]::new($blobHeaderBytes.Length + $pointerBytes.Length)
        [Array]::Copy($blobHeaderBytes, 0, $blobInputBytes, 0, $blobHeaderBytes.Length)
        [Array]::Copy(
            $pointerBytes,
            0,
            $blobInputBytes,
            $blobHeaderBytes.Length,
            $pointerBytes.Length)
        $expectedPointerBlob = [Convert]::ToHexString(
            [Security.Cryptography.SHA1]::HashData($blobInputBytes)
        ).ToLowerInvariant()
        $headPointerBlob = (& git -C $repositoryRoot rev-parse "HEAD:$lfsRelativePath").Trim()
        if ($LASTEXITCODE -ne 0) {
            throw '无法读取 LFS clean 合同 HEAD pointer blob 身份。'
        }
        $indexEntry = @(& git -C $repositoryRoot ls-files --stage -- $lfsRelativePath)
        if ($LASTEXITCODE -ne 0 -or $indexEntry.Count -ne 1) {
            throw '无法读取 LFS clean 合同 index pointer blob 身份。'
        }
        $indexPointerBlob = [string]($indexEntry[0] -split ' ')[1]
        if ($headPointerBlob -cne $expectedPointerBlob -or
            $indexPointerBlob -cne $expectedPointerBlob) {
            throw (
                'LFS clean 合同的 HEAD/index 未保持严格三行 pointer 原始字节；' +
                "expected=$expectedPointerBlob head=$headPointerBlob index=$indexPointerBlob。")
        }

        [IO.File]::WriteAllBytes(
            (Join-Path $repositoryRoot $lfsRelativePath),
            $entityBytes)
        $rawBaselineStatus = @(& git -C $repositoryRoot status `
                --porcelain=v1 `
                --untracked-files=all `
                -- `
                $lfsRelativePath)
        if ($LASTEXITCODE -ne 0 -or
            $rawBaselineStatus.Count -ne 1 -or
            $rawBaselineStatus[0].Substring(0, 2) -cne ' M' -or
            -not $rawBaselineStatus[0].StartsWith(' M "', [StringComparison]::Ordinal)) {
            throw (
                'LFS clean 合同未建立 raw Git 精确未暂存 M 与引号路径基线：' +
                "$($rawBaselineStatus -join '；')。")
        }

        $matchingIdentity = Get-TemporaryGitRepositoryControlIdentity `
            -RepositoryRoot $repositoryRoot
        $matchingStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $repositoryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $FrozenRelativePaths)
        Assert-TemporaryGitRepositoryControlIdentity `
            -Expected $matchingIdentity `
            -RepositoryRoot $repositoryRoot `
            -Description '匹配 LFS 实体的共享 Git 状态调用'
        if ($matchingStatus.Count -ne 0) {
            throw (
                '匹配 pointer OID 与 size 的 LFS 实体未被 clean/no-write 合同抑制：' +
                "$($matchingStatus -join '；')。")
        }

        $wrongHashBytes = [byte[]]$entityBytes.Clone()
        $wrongHashBytes[0] = $wrongHashBytes[0] -bxor 0xff
        [IO.File]::WriteAllBytes(
            (Join-Path $repositoryRoot $lfsRelativePath),
            $wrongHashBytes)
        $wrongHashIdentity = Get-TemporaryGitRepositoryControlIdentity `
            -RepositoryRoot $repositoryRoot
        $wrongHashStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $repositoryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $FrozenRelativePaths)
        Assert-TemporaryGitRepositoryControlIdentity `
            -Expected $wrongHashIdentity `
            -RepositoryRoot $repositoryRoot `
            -Description '错误 LFS SHA-256 的共享 Git 状态调用'
        if ($wrongHashStatus.Count -ne 1 -or
            $wrongHashStatus[0].Substring(0, 2) -cne ' M') {
            throw "错误 LFS SHA-256 被错误抑制：$($wrongHashStatus -join '；')。"
        }

        $wrongLengthBytes = [byte[]]::new($entityBytes.Length + 1)
        [Array]::Copy($entityBytes, $wrongLengthBytes, $entityBytes.Length)
        $wrongLengthBytes[$wrongLengthBytes.Length - 1] = 42
        [IO.File]::WriteAllBytes(
            (Join-Path $repositoryRoot $lfsRelativePath),
            $wrongLengthBytes)
        $wrongLengthIdentity = Get-TemporaryGitRepositoryControlIdentity `
            -RepositoryRoot $repositoryRoot
        $wrongLengthStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $repositoryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $FrozenRelativePaths)
        Assert-TemporaryGitRepositoryControlIdentity `
            -Expected $wrongLengthIdentity `
            -RepositoryRoot $repositoryRoot `
            -Description '错误 LFS size 的共享 Git 状态调用'
        if ($wrongLengthStatus.Count -ne 1 -or
            $wrongLengthStatus[0].Substring(0, 2) -cne ' M') {
            throw "错误 LFS size 被错误抑制：$($wrongLengthStatus -join '；')。"
        }

        [IO.File]::WriteAllBytes(
            (Join-Path $repositoryRoot $lfsRelativePath),
            $entityBytes)
        & git -C $repositoryRoot add -- $lfsRelativePath
        if ($LASTEXITCODE -ne 0) {
            throw '无法建立 staged LFS M 负例。'
        }
        $stagedIdentity = Get-TemporaryGitRepositoryControlIdentity `
            -RepositoryRoot $repositoryRoot
        $stagedStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $repositoryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $FrozenRelativePaths)
        Assert-TemporaryGitRepositoryControlIdentity `
            -Expected $stagedIdentity `
            -RepositoryRoot $repositoryRoot `
            -Description 'staged LFS M 的共享 Git 状态调用'
        if ($stagedStatus.Count -ne 1 -or
            $stagedStatus[0].Substring(0, 2) -cne 'M ') {
            throw "staged LFS M 被错误抑制：$($stagedStatus -join '；')。"
        }

        [IO.File]::WriteAllBytes(
            (Join-Path $repositoryRoot $lfsRelativePath),
            $wrongHashBytes)
        $doubleModifiedIdentity = Get-TemporaryGitRepositoryControlIdentity `
            -RepositoryRoot $repositoryRoot
        $doubleModifiedStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $repositoryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $FrozenRelativePaths)
        Assert-TemporaryGitRepositoryControlIdentity `
            -Expected $doubleModifiedIdentity `
            -RepositoryRoot $repositoryRoot `
            -Description 'LFS MM 的共享 Git 状态调用'
        if ($doubleModifiedStatus.Count -ne 1 -or
            $doubleModifiedStatus[0].Substring(0, 2) -cne 'MM') {
            throw "LFS MM 被错误抑制：$($doubleModifiedStatus -join '；')。"
        }

        & git -C $repositoryRoot reset --quiet HEAD -- $lfsRelativePath
        if ($LASTEXITCODE -ne 0) {
            throw '无法恢复 LFS clean 合同临时 index 基线。'
        }
        [IO.File]::WriteAllBytes(
            (Join-Path $repositoryRoot $lfsRelativePath),
            $entityBytes)
        [IO.File]::WriteAllText(
            (Join-Path $repositoryRoot $nonLfsRelativePath),
            "non-lfs-changed`n",
            [Text.UTF8Encoding]::new($false))
        Remove-Item -LiteralPath (Join-Path $repositoryRoot $deletedRelativePath) -Force
        [IO.File]::WriteAllText(
            (Join-Path $repositoryRoot $untrackedRelativePath),
            "untracked`n",
            [Text.UTF8Encoding]::new($false))
        $ordinaryIdentity = Get-TemporaryGitRepositoryControlIdentity `
            -RepositoryRoot $repositoryRoot
        $ordinaryStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $repositoryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $FrozenRelativePaths)
        Assert-TemporaryGitRepositoryControlIdentity `
            -Expected $ordinaryIdentity `
            -RepositoryRoot $repositoryRoot `
            -Description '非 LFS、删除与未跟踪负例的共享 Git 状态调用'
        $ordinaryStatusText = $ordinaryStatus -join [Environment]::NewLine
        if ($ordinaryStatus.Count -ne 3 -or
            $ordinaryStatusText -notmatch ' M Assets/Plain/non-lfs\.txt' -or
            $ordinaryStatusText -notmatch ' D Assets/Plain/deleted\.txt' -or
            $ordinaryStatusText -notmatch '\?\? Assets/Plain/untracked\.txt') {
            throw "非 LFS、删除或未跟踪状态被错误抑制：$ordinaryStatusText。"
        }

        & git -C $repositoryRoot add -- $nonLfsRelativePath $deletedRelativePath
        if ($LASTEXITCODE -ne 0) {
            throw '无法暂存普通负例清理。'
        }
        Remove-Item -LiteralPath (Join-Path $repositoryRoot $untrackedRelativePath) -Force
        & git -C $repositoryRoot mv -- $renameSourceRelativePath $renameTargetRelativePath
        if ($LASTEXITCODE -ne 0) {
            throw '无法建立 Unicode 重命名状态负例。'
        }
        $renameIdentity = Get-TemporaryGitRepositoryControlIdentity `
            -RepositoryRoot $repositoryRoot
        $renameStatus = @(Get-FrameworkGitStatus `
                -ProjectRoot $repositoryRoot `
                -UntrackedFiles all `
                -ExcludedRelativePaths $FrozenRelativePaths)
        Assert-TemporaryGitRepositoryControlIdentity `
            -Expected $renameIdentity `
            -RepositoryRoot $repositoryRoot `
            -Description 'Unicode 重命名状态的共享 Git 状态调用'
        $renameStatusText = $renameStatus -join [Environment]::NewLine
        if ($renameStatusText -notmatch 'R ' -or
            $renameStatusText -notmatch [regex]::Escape($renameSourceRelativePath) -or
            $renameStatusText -notmatch [regex]::Escape($renameTargetRelativePath)) {
            throw "Unicode 重命名路径未被二进制安全保留：$renameStatusText。"
        }

        return [pscustomobject]@{
            pointerBlob = $expectedPointerBlob
            entitySha256 = $entitySha256
            entitySize = $entityBytes.Length
            rawStatusCode = $rawBaselineStatus[0].Substring(0, 2)
            matchingIdentity = $matchingIdentity
        }
    }
    finally {
        if (Test-Path -LiteralPath $repositoryRoot -PathType Container) {
            $resolvedRepositoryRoot = [IO.Path]::GetFullPath($repositoryRoot)
            if (-not $resolvedRepositoryRoot.StartsWith(
                    $TemporaryPrefix,
                    [StringComparison]::OrdinalIgnoreCase)) {
                throw "拒绝清理越出系统临时根目录的 LFS clean 合同仓库：$resolvedRepositoryRoot。"
            }
            Remove-Item -LiteralPath $resolvedRepositoryRoot -Recurse -Force
        }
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

$frozenRelativePaths = @(Get-FrameworkFrozenGitStatusExcludedRelativePaths)
if ($frozenRelativePaths.Count -ne 1 -or
    [string]$frozenRelativePaths[0] -cne 'Assets/TextMesh Pro/Fonts/LiberationSans.ttf') {
    throw '共享冻结路径合同没有返回唯一规范相对路径。'
}
$lfsCleanContract = Invoke-FrameworkGitLfsCleanContractTest `
    -TemporaryBase $temporaryBase `
    -TemporaryPrefix $temporaryPrefix `
    -FrozenRelativePaths $frozenRelativePaths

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

    if ([string]$frozenRelativePaths[0] -cne $excludedRelativePath) {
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
        '原始字节、删除恢复、冻结排除路径全程 no-read、LFS clean/no-write、精确 Git 状态、额外文件暴露与临时仓库控制身份不变均通过；' +
        "indexLength=$($indexIdentity.length) indexMtimeUtc=$($indexIdentity.lastWriteTimeUtc) indexSha256=$($indexIdentity.sha256) " +
        "lfsPointerBlob=$($lfsCleanContract.pointerBlob) lfsEntitySha256=$($lfsCleanContract.entitySha256) " +
        "lfsEntitySize=$($lfsCleanContract.entitySize) rawStatusCode='$($lfsCleanContract.rawStatusCode)' " +
        "lfsIndexLength=$($lfsCleanContract.matchingIdentity.index.length) " +
        "lfsIndexMtimeUtc=$($lfsCleanContract.matchingIdentity.index.lastWriteTimeUtc) " +
        "lfsIndexSha256=$($lfsCleanContract.matchingIdentity.index.sha256) " +
        "lfsConfigLength=$($lfsCleanContract.matchingIdentity.config.length) " +
        "lfsConfigMtimeUtc=$($lfsCleanContract.matchingIdentity.config.lastWriteTimeUtc) " +
        "lfsConfigSha256=$($lfsCleanContract.matchingIdentity.config.sha256) " +
        "lfsHooksFileCount=$($lfsCleanContract.matchingIdentity.hooks.fileCount) " +
        "lfsHooksTotalBytes=$($lfsCleanContract.matchingIdentity.hooks.totalBytes) " +
        "lfsHooksManifestSha256=$($lfsCleanContract.matchingIdentity.hooks.manifestSha256)。")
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

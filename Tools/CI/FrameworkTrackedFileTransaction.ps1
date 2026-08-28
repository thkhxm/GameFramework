[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert-FrameworkTransactionPathInsideRoot {
    param(
        [Parameter(Mandatory = $true)]
        [string]$CandidatePath,

        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $candidate = [IO.Path]::GetFullPath($CandidatePath).TrimEnd('\', '/')
    $root = [IO.Path]::GetFullPath($RootPath).TrimEnd('\', '/')
    $prefix = $root + [IO.Path]::DirectorySeparatorChar
    if (-not $candidate.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "$Description 不在允许根目录内：$candidate。"
    }

    return $candidate
}

function Get-FrameworkGitTrackedPaths {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot
    )

    $processInfo = [Diagnostics.ProcessStartInfo]::new()
    $processInfo.FileName = 'git'
    $processInfo.UseShellExecute = $false
    $processInfo.RedirectStandardOutput = $true
    $processInfo.RedirectStandardError = $true
    $processInfo.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $processInfo.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)
    [void]$processInfo.ArgumentList.Add('-C')
    [void]$processInfo.ArgumentList.Add($ProjectRoot)
    [void]$processInfo.ArgumentList.Add('ls-files')
    [void]$processInfo.ArgumentList.Add('--cached')
    [void]$processInfo.ArgumentList.Add('--full-name')
    [void]$processInfo.ArgumentList.Add('-z')

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $processInfo
    try {
        if (-not $process.Start()) {
            throw '无法启动 Git 受跟踪文件枚举进程。'
        }

        $standardOutput = $process.StandardOutput.ReadToEnd()
        $standardError = $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        if ($process.ExitCode -ne 0) {
            throw "Git 受跟踪文件枚举失败，退出码：$($process.ExitCode)；$standardError"
        }
    }
    finally {
        $process.Dispose()
    }

    $paths = @($standardOutput.Split([char]0, [StringSplitOptions]::RemoveEmptyEntries))
    if ($paths.Count -eq 0) {
        throw 'Git 没有返回任何受跟踪文件，拒绝建立空事务快照。'
    }

    return $paths
}

function Get-FrameworkTransactionFileState {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    if (-not (Test-Path -LiteralPath $Path)) {
        return [ordered]@{
            exists = $false
            bytes = 0L
            sha256 = $null
        }
    }

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "受跟踪路径不是普通文件：$Path。"
    }

    $item = Get-Item -LiteralPath $Path -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "受跟踪路径是重解析点，无法保证按原始字节安全恢复：$Path。"
    }

    return [ordered]@{
        exists = $true
        bytes = [long]$item.Length
        sha256 = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
}

function New-FrameworkTrackedFileTransaction {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string]$SnapshotRoot,

        [string[]]$ExcludedRelativePaths = @()
    )

    $project = (Resolve-Path -LiteralPath $ProjectRoot).Path.TrimEnd('\', '/')
    $snapshot = Assert-FrameworkTransactionPathInsideRoot `
        -CandidatePath $SnapshotRoot `
        -RootPath $project `
        -Description '受跟踪文件事务快照目录'
    if (Test-Path -LiteralPath $snapshot) {
        throw "受跟踪文件事务快照目录已存在，拒绝混入旧快照：$snapshot。"
    }

    $snapshotRelativePath = [IO.Path]::GetRelativePath($project, $snapshot).Replace('\', '/')
    & git -C $project check-ignore -q -- $snapshotRelativePath
    if ($LASTEXITCODE -ne 0) {
        throw "受跟踪文件事务快照目录必须被 .gitignore 明确忽略：$snapshotRelativePath。"
    }

    $trackedPaths = @(Get-FrameworkGitTrackedPaths -ProjectRoot $project)
    $duplicates = @($trackedPaths |
        Group-Object { $_.ToLowerInvariant() } |
        Where-Object Count -gt 1)
    if ($duplicates.Count -gt 0) {
        throw '受跟踪文件在当前大小写不敏感文件系统中存在冲突，无法安全建立事务。'
    }

    $trackedPathSet = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($trackedPath in $trackedPaths) {
        [void]$trackedPathSet.Add($trackedPath.Replace('\', '/'))
    }

    $excludedPathSet = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($excludedRelativePath in @($ExcludedRelativePaths)) {
        if ([string]::IsNullOrWhiteSpace($excludedRelativePath)) {
            throw '受跟踪文件事务排除路径不得为空。'
        }

        $normalizedExcludedPath = $excludedRelativePath.Replace('\', '/')
        if ([IO.Path]::IsPathRooted($normalizedExcludedPath) -or
            $normalizedExcludedPath -match '(^|/)\.\.(/|$)') {
            throw "受跟踪文件事务排除路径必须是仓库内相对路径：$excludedRelativePath。"
        }
        if (-not $trackedPathSet.Contains($normalizedExcludedPath)) {
            throw "受跟踪文件事务排除路径不是当前受跟踪文件：$normalizedExcludedPath。"
        }
        if (-not $excludedPathSet.Add($normalizedExcludedPath)) {
            throw "受跟踪文件事务排除路径重复：$normalizedExcludedPath。"
        }
    }

    $dataRoot = Join-Path $snapshot 'files'
    New-Item -ItemType Directory -Path $dataRoot -Force | Out-Null
    $entries = [Collections.Generic.List[object]]::new()
    $excludedEntries = [Collections.Generic.List[object]]::new()
    try {
        foreach ($relativePath in $trackedPaths) {
            if ([IO.Path]::IsPathRooted($relativePath) -or
                $relativePath -match '(^|[\\/])\.\.([\\/]|$)') {
                throw "Git 返回了越界的受跟踪相对路径：$relativePath。"
            }

            $sourcePath = Assert-FrameworkTransactionPathInsideRoot `
                -CandidatePath (Join-Path $project $relativePath) `
                -RootPath $project `
                -Description '受跟踪文件'
            $state = Get-FrameworkTransactionFileState -Path $sourcePath
            $normalizedRelativePath = $relativePath.Replace('\', '/')
            if ($excludedPathSet.Contains($normalizedRelativePath)) {
                $excludedEntries.Add([pscustomobject]@{
                        path = $normalizedRelativePath
                        existed = [bool]$state.exists
                        bytes = [long]$state.bytes
                        sha256 = if ([bool]$state.exists) { [string]$state.sha256 } else { $null }
                        excluded = $true
                    })
                continue
            }

            $snapshotPath = $null
            if ([bool]$state.exists) {
                $snapshotPath = Assert-FrameworkTransactionPathInsideRoot `
                    -CandidatePath (Join-Path $dataRoot $relativePath) `
                    -RootPath $snapshot `
                    -Description '受跟踪文件快照'
                $snapshotParent = Split-Path -Parent $snapshotPath
                New-Item -ItemType Directory -Path $snapshotParent -Force | Out-Null
                [IO.File]::Copy($sourcePath, $snapshotPath, $false)

                $snapshotState = Get-FrameworkTransactionFileState -Path $snapshotPath
                if ([long]$snapshotState.bytes -ne [long]$state.bytes -or
                    [string]$snapshotState.sha256 -cne [string]$state.sha256) {
                    throw "受跟踪文件快照摘要复核失败：$relativePath。"
                }
            }

            $entries.Add([pscustomobject]@{
                    path = $normalizedRelativePath
                    existed = [bool]$state.exists
                    bytes = [long]$state.bytes
                    sha256 = if ([bool]$state.exists) { [string]$state.sha256 } else { $null }
                    snapshotPath = $snapshotPath
                    excluded = $false
                })
        }

        $baselinePath = Join-Path $snapshot 'transaction-baseline.json'
        [ordered]@{
            schemaVersion = 1
            projectRoot = $project
            createdUtc = [DateTime]::UtcNow.ToString('O')
            trackedFileCount = $entries.Count
            excludedTrackedFileCount = $excludedEntries.Count
            excludedPaths = @($excludedEntries.path)
            files = @($entries | ForEach-Object {
                    [ordered]@{
                        path = $_.path
                        existed = $_.existed
                        bytes = $_.bytes
                        sha256 = $_.sha256
                    }
                })
        } | ConvertTo-Json -Depth 8 |
            Set-Content -LiteralPath $baselinePath -Encoding utf8NoBOM
    }
    catch {
        if (Test-Path -LiteralPath $snapshot -PathType Container) {
            Remove-Item -LiteralPath $snapshot -Recurse -Force
        }

        throw
    }

    Write-Host "[FRAMEWORK_TRACKED_TRANSACTION_SNAPSHOT_READY] files=$($entries.Count) excluded=$($excludedEntries.Count) root=$snapshot"
    return [pscustomobject]@{
        schemaVersion = 1
        projectRoot = $project
        snapshotRoot = $snapshot
        entries = @($entries)
        excludedEntries = @($excludedEntries)
    }
}

function Get-FrameworkTrackedFileTransactionChanges {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [object]$Transaction
    )

    $project = [string]$Transaction.projectRoot
    $changes = [Collections.Generic.List[object]]::new()
    foreach ($entry in @($Transaction.entries) + @($Transaction.excludedEntries)) {
        $path = Assert-FrameworkTransactionPathInsideRoot `
            -CandidatePath (Join-Path $project ([string]$entry.path)) `
            -RootPath $project `
            -Description '待审计受跟踪文件'
        $state = Get-FrameworkTransactionFileState -Path $path
        $kind = $null
        if ([bool]$entry.existed -and -not [bool]$state.exists) {
            $kind = 'deleted'
        }
        elseif (-not [bool]$entry.existed -and [bool]$state.exists) {
            $kind = 'created'
        }
        elseif ([bool]$entry.existed -and
            ([long]$state.bytes -ne [long]$entry.bytes -or
                [string]$state.sha256 -cne [string]$entry.sha256)) {
            $kind = 'modified'
        }

        if ($null -ne $kind) {
            $changes.Add([pscustomobject]@{
                    path = [string]$entry.path
                    kind = $kind
                    excluded = [bool]$entry.excluded
                    beforeBytes = [long]$entry.bytes
                    beforeSha256 = $entry.sha256
                    afterBytes = [long]$state.bytes
                    afterSha256 = $state.sha256
                })
        }
    }

    return @($changes)
}

function Restore-FrameworkTrackedFileTransaction {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [object]$Transaction
    )

    $project = [string]$Transaction.projectRoot
    $snapshot = Assert-FrameworkTransactionPathInsideRoot `
        -CandidatePath ([string]$Transaction.snapshotRoot) `
        -RootPath $project `
        -Description '受跟踪文件事务快照目录'
    if (-not (Test-Path -LiteralPath $snapshot -PathType Container)) {
        throw "受跟踪文件事务快照目录不存在：$snapshot。"
    }

    foreach ($entry in @($Transaction.entries)) {
        $destination = Assert-FrameworkTransactionPathInsideRoot `
            -CandidatePath (Join-Path $project ([string]$entry.path)) `
            -RootPath $project `
            -Description '受跟踪文件恢复目标'
        if ([bool]$entry.existed) {
            $snapshotPath = Assert-FrameworkTransactionPathInsideRoot `
                -CandidatePath ([string]$entry.snapshotPath) `
                -RootPath $snapshot `
                -Description '受跟踪文件恢复快照'
            $snapshotState = Get-FrameworkTransactionFileState -Path $snapshotPath
            if (-not [bool]$snapshotState.exists -or
                [long]$snapshotState.bytes -ne [long]$entry.bytes -or
                [string]$snapshotState.sha256 -cne [string]$entry.sha256) {
                throw "恢复前快照摘要已失配：$($entry.path)。"
            }

            $destinationParent = Split-Path -Parent $destination
            New-Item -ItemType Directory -Path $destinationParent -Force | Out-Null
            if (Test-Path -LiteralPath $destination -PathType Leaf) {
                $destinationItem = Get-Item -LiteralPath $destination -Force
                if (($destinationItem.Attributes -band [IO.FileAttributes]::ReadOnly) -ne 0) {
                    $destinationItem.Attributes = $destinationItem.Attributes -band (-bnot [IO.FileAttributes]::ReadOnly)
                }
            }
            elseif (Test-Path -LiteralPath $destination) {
                throw "受跟踪文件恢复目标被非文件占用：$destination。"
            }

            [IO.File]::Copy($snapshotPath, $destination, $true)
        }
        elseif (Test-Path -LiteralPath $destination) {
            if (-not (Test-Path -LiteralPath $destination -PathType Leaf)) {
                throw "原本缺失的受跟踪文件恢复目标被非文件占用：$destination。"
            }

            Remove-Item -LiteralPath $destination -Force
        }
    }

    $remainingChanges = @(Get-FrameworkTrackedFileTransactionChanges -Transaction $Transaction)
    if ($remainingChanges.Count -gt 0) {
        $excludedChanges = @($remainingChanges | Where-Object excluded)
        if ($excludedChanges.Count -gt 0) {
            throw "事务排除的受跟踪文件发生变化，已按合同拒绝自动还原：$($excludedChanges.path -join ', ')。"
        }

        throw "受跟踪文件事务恢复后仍有 $($remainingChanges.Count) 个文件摘要不匹配：$($remainingChanges.path -join ', ')。"
    }

    Remove-Item -LiteralPath $snapshot -Recurse -Force
    Write-Output "[FRAMEWORK_TRACKED_TRANSACTION_RESTORED] files=$(@($Transaction.entries).Count)"
}

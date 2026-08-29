Set-StrictMode -Version Latest

function Assert-FrameworkHydrationCondition {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [bool]$Condition,

        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

function Get-FrameworkHydrationBytesSha256 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$Bytes
    )

    return [Convert]::ToHexString(
        [Security.Cryptography.SHA256]::HashData($Bytes)
    ).ToLowerInvariant()
}

function Get-FrameworkHydrationFileSha256 {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $stream = [IO.FileStream]::new(
        $Path,
        [IO.FileMode]::Open,
        [IO.FileAccess]::Read,
        [IO.FileShare]::Read)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return [Convert]::ToHexString(
            $sha256.ComputeHash($stream)
        ).ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
        $stream.Dispose()
    }
}

function Test-FrameworkHydrationBytesEqual {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$Left,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$Right
    )

    if ($Left.Length -ne $Right.Length) {
        return $false
    }
    for ($index = 0; $index -lt $Left.Length; $index++) {
        if ($Left[$index] -ne $Right[$index]) {
            return $false
        }
    }
    return $true
}

function ConvertFrom-FrameworkHydrationUtf8Bytes {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$Bytes,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    try {
        return [Text.UTF8Encoding]::new($false, $true).GetString($Bytes)
    }
    catch [Text.DecoderFallbackException] {
        throw "$Description 不是合法 UTF-8。"
    }
}

function New-FrameworkHydrationProcessStartInfo {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [string[]]$ArgumentList,

        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory,

        [AllowNull()]
        [hashtable]$Environment,

        [switch]$ClearGitEnvironment
    )

    if (-not [IO.Path]::IsPathFullyQualified($FilePath)) {
        throw "进程路径必须是完整路径：$FilePath。"
    }
    $executable = [IO.Path]::GetFullPath($FilePath)
    if (-not [IO.File]::Exists($executable)) {
        throw "进程文件不存在：$executable。"
    }
    $executableAttributes = [IO.File]::GetAttributes($executable)
    if (($executableAttributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "进程文件不得是 reparse point：$executable。"
    }

    $working = [IO.Path]::GetFullPath($WorkingDirectory)
    if (-not [IO.Directory]::Exists($working)) {
        throw "进程工作目录不存在：$working。"
    }

    $processInfo = [Diagnostics.ProcessStartInfo]::new()
    $processInfo.FileName = $executable
    $processInfo.WorkingDirectory = $working
    $processInfo.UseShellExecute = $false
    $processInfo.CreateNoWindow = $true
    $processInfo.RedirectStandardInput = $true
    $processInfo.RedirectStandardOutput = $true
    $processInfo.RedirectStandardError = $true
    $processInfo.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)

    if ($ClearGitEnvironment) {
        $gitEnvironmentNames = @($processInfo.Environment.Keys | Where-Object {
                ([string]$_).StartsWith(
                    'GIT_',
                    [StringComparison]::OrdinalIgnoreCase)
            })
        foreach ($gitEnvironmentName in $gitEnvironmentNames) {
            $null = $processInfo.Environment.Remove(
                [string]$gitEnvironmentName)
        }
    }

    if ($null -ne $Environment) {
        foreach ($environmentName in $Environment.Keys) {
            if ([string]::IsNullOrWhiteSpace([string]$environmentName)) {
                throw '进程环境变量名称不得为空。'
            }
            $environmentValue = $Environment[$environmentName]
            if ($null -eq $environmentValue) {
                $null = $processInfo.Environment.Remove(
                    [string]$environmentName)
            }
            else {
                $processInfo.Environment[[string]$environmentName] =
                    [string]$environmentValue
            }
        }
    }

    foreach ($argument in $ArgumentList) {
        if ($null -eq $argument -or $argument.IndexOf([char]0) -ge 0) {
            throw '进程参数不得为 null 或包含 NUL。'
        }
        $null = $processInfo.ArgumentList.Add([string]$argument)
    }

    return $processInfo
}

function Invoke-FrameworkHydrationProcessBytes {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [string[]]$ArgumentList,

        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$InputBytes,

        [AllowNull()]
        [hashtable]$Environment,

        [switch]$ClearGitEnvironment
    )

    $processInfo = New-FrameworkHydrationProcessStartInfo `
        -FilePath $FilePath `
        -ArgumentList $ArgumentList `
        -WorkingDirectory $WorkingDirectory `
        -Environment $Environment `
        -ClearGitEnvironment:$ClearGitEnvironment
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $processInfo
    $stdoutMemory = [IO.MemoryStream]::new()
    $started = $false
    try {
        if (-not $process.Start()) {
            throw "无法启动进程：$FilePath。"
        }
        $started = $true
        $stdoutTask = $process.StandardOutput.BaseStream.CopyToAsync(
            $stdoutMemory)
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if ($InputBytes.Length -gt 0) {
            $process.StandardInput.BaseStream.Write(
                $InputBytes,
                0,
                $InputBytes.Length)
        }
        $process.StandardInput.Close()
        $process.WaitForExit()
        $null = $stdoutTask.GetAwaiter().GetResult()
        [string]$stderr = $stderrTask.GetAwaiter().GetResult()
        [byte[]]$stdout = $stdoutMemory.ToArray()
        return [pscustomobject]@{
            ExitCode = [int]$process.ExitCode
            Stdout = $stdout
            Stderr = $stderr
        }
    }
    finally {
        if ($started -and -not $process.HasExited) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $stdoutMemory.Dispose()
        $process.Dispose()
    }
}

function Invoke-FrameworkHydrationProcessToFile {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [string[]]$ArgumentList,

        [Parameter(Mandatory = $true)]
        [string]$WorkingDirectory,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$InputBytes,

        [Parameter(Mandatory = $true)]
        [string]$OutputPath,

        [AllowNull()]
        [hashtable]$Environment,

        [switch]$ClearGitEnvironment
    )

    if ([string]::IsNullOrWhiteSpace($OutputPath)) {
        throw '进程输出文件路径不得为空。'
    }
    $output = [IO.Path]::GetFullPath($OutputPath)
    $outputParent = [IO.Path]::GetDirectoryName($output)
    if ([string]::IsNullOrWhiteSpace($outputParent) -or
        -not [IO.Directory]::Exists($outputParent)) {
        throw "进程输出文件父目录不存在：$output。"
    }
    if ([IO.File]::Exists($output) -or [IO.Directory]::Exists($output)) {
        throw "进程输出目标必须预先不存在：$output。"
    }

    $processInfo = New-FrameworkHydrationProcessStartInfo `
        -FilePath $FilePath `
        -ArgumentList $ArgumentList `
        -WorkingDirectory $WorkingDirectory `
        -Environment $Environment `
        -ClearGitEnvironment:$ClearGitEnvironment
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $processInfo
    $outputStream = [IO.FileStream]::new(
        $output,
        [IO.FileMode]::CreateNew,
        [IO.FileAccess]::Write,
        [IO.FileShare]::None)
    $started = $false
    try {
        if (-not $process.Start()) {
            throw "无法启动进程：$FilePath。"
        }
        $started = $true
        $stdoutTask = $process.StandardOutput.BaseStream.CopyToAsync(
            $outputStream)
        $stderrTask = $process.StandardError.ReadToEndAsync()
        if ($InputBytes.Length -gt 0) {
            $process.StandardInput.BaseStream.Write(
                $InputBytes,
                0,
                $InputBytes.Length)
        }
        $process.StandardInput.Close()
        $process.WaitForExit()
        $null = $stdoutTask.GetAwaiter().GetResult()
        [string]$stderr = $stderrTask.GetAwaiter().GetResult()
        $outputStream.Flush($true)
        if ($process.ExitCode -ne 0) {
            throw "进程退出码非零：$($process.ExitCode)；$stderr"
        }
    }
    finally {
        if ($started -and -not $process.HasExited) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $outputStream.Dispose()
        $process.Dispose()
    }
}

function Invoke-FrameworkHydrationGitReadOnly {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$GitPath,

        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [string[]]$ArgumentList
    )

    $arguments = [Collections.Generic.List[string]]::new()
    $arguments.Add('-C')
    $arguments.Add($ProjectRoot)
    foreach ($argument in $ArgumentList) {
        $arguments.Add($argument)
    }
    return Invoke-FrameworkHydrationProcessBytes `
        -FilePath $GitPath `
        -ArgumentList $arguments.ToArray() `
        -WorkingDirectory $ProjectRoot `
        -InputBytes ([byte[]]::new(0)) `
        -Environment @{
            GIT_OPTIONAL_LOCKS = '0'
            GIT_TERMINAL_PROMPT = '0'
        } `
        -ClearGitEnvironment
}

function Get-FrameworkHydrationCanonicalTempRoot {
    [CmdletBinding()]
    param(
        [AllowEmptyString()]
        [string]$TempPath = [IO.Path]::GetTempPath()
    )

    if ([string]::IsNullOrWhiteSpace($TempPath) -or
        $TempPath.IndexOf([char]0) -ge 0) {
        throw '系统 Temp 根不得为空或包含 NUL。'
    }
    $canonical = [IO.Path]::GetFullPath($TempPath).TrimEnd(
        [char[]]@('\', '/'))
    if ([string]::IsNullOrWhiteSpace($canonical)) {
        throw '系统 Temp 根规范化后不得为空。'
    }
    return $canonical
}

function Resolve-FrameworkHydrationContainedPath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,

        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$RelativePath
    )

    if ([string]::IsNullOrWhiteSpace($Root) -or
        $Root.IndexOf([char]0) -ge 0) {
        throw '包含路径根目录不得为空或包含 NUL。'
    }
    if ([string]::IsNullOrWhiteSpace($RelativePath) -or
        $RelativePath.IndexOf([char]0) -ge 0) {
        throw '相对路径不得为空或包含 NUL。'
    }
    if ([IO.Path]::IsPathRooted($RelativePath)) {
        throw "相对路径不得是 rooted path：$RelativePath。"
    }

    $canonicalRelativePath = $RelativePath.Replace('\', '/')
    $segments = @($canonicalRelativePath.Split('/'))
    if ($segments.Count -eq 0 -or @($segments | Where-Object {
                [string]::IsNullOrWhiteSpace($_) -or
                $_ -ceq '.' -or
                $_ -ceq '..'
            }).Count -ne 0) {
        throw "相对路径包含空段或穿越段：$RelativePath。"
    }

    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    if ([string]::IsNullOrWhiteSpace($rootPath)) {
        throw '包含路径根目录规范化后不得为空。'
    }
    $nativeRelativePath = $canonicalRelativePath.Replace(
        '/',
        [IO.Path]::DirectorySeparatorChar)
    $candidate = [IO.Path]::GetFullPath(
        [IO.Path]::Combine($rootPath, $nativeRelativePath))
    $prefix = $rootPath + [IO.Path]::DirectorySeparatorChar
    if (-not $candidate.StartsWith(
            $prefix,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "相对路径解析到根目录外：$RelativePath。"
    }
    return $candidate
}

function Assert-FrameworkHydrationPathChainWithoutReparse {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,

        [Parameter(Mandatory = $true)]
        [string]$Path,

        [switch]$RequireLeaf
    )

    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    $candidate = [IO.Path]::GetFullPath($Path)
    if ($candidate -cne $rootPath) {
        $relative = [IO.Path]::GetRelativePath($rootPath, $candidate)
        $null = Resolve-FrameworkHydrationContainedPath `
            -Root $rootPath `
            -RelativePath $relative
    }
    if (-not [IO.Directory]::Exists($rootPath)) {
        throw "路径链根目录不存在：$rootPath。"
    }

    $rootAttributes = [IO.File]::GetAttributes($rootPath)
    if (($rootAttributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "路径链根目录不得是 reparse point：$rootPath。"
    }

    if ($candidate -cne $rootPath) {
        $relative = [IO.Path]::GetRelativePath($rootPath, $candidate)
        $current = $rootPath
        foreach ($segment in $relative.Split(
                [IO.Path]::DirectorySeparatorChar,
                [StringSplitOptions]::RemoveEmptyEntries)) {
            $current = [IO.Path]::Combine($current, $segment)
            if (-not [IO.File]::Exists($current) -and
                -not [IO.Directory]::Exists($current)) {
                continue
            }
            $attributes = [IO.File]::GetAttributes($current)
            if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "路径链不得包含 reparse point：$current。"
            }
        }
    }

    if ($RequireLeaf -and
        -not [IO.File]::Exists($candidate) -and
        -not [IO.Directory]::Exists($candidate)) {
        throw "路径链叶节点不存在：$candidate。"
    }
}

function New-FrameworkHydrationContainedParentDirectory {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,

        [Parameter(Mandatory = $true)]
        [string]$RelativePath
    )

    $candidate = Resolve-FrameworkHydrationContainedPath `
        -Root $Root `
        -RelativePath $RelativePath
    $parent = [IO.Path]::GetDirectoryName($candidate)
    if ([string]::IsNullOrWhiteSpace($parent)) {
        throw "无法解析包含路径父目录：$candidate。"
    }

    $rootPath = [IO.Path]::GetFullPath($Root).TrimEnd('\', '/')
    Assert-FrameworkHydrationPathChainWithoutReparse `
        -Root $rootPath `
        -Path $rootPath `
        -RequireLeaf
    $relativeParent = [IO.Path]::GetRelativePath($rootPath, $parent)
    $current = $rootPath
    if ($relativeParent -cne '.') {
        foreach ($segment in $relativeParent.Split(
                [IO.Path]::DirectorySeparatorChar,
                [StringSplitOptions]::RemoveEmptyEntries)) {
            $current = [IO.Path]::Combine($current, $segment)
            if (-not [IO.Directory]::Exists($current)) {
                $null = [IO.Directory]::CreateDirectory($current)
            }
            $attributes = [IO.File]::GetAttributes($current)
            if (($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "新建目录链不得包含 reparse point：$current。"
            }
        }
    }
    return $candidate
}

function Assert-FrameworkHydrationTaskRootBoundary {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$TaskRoot,

        [Parameter(Mandatory = $true)]
        [string]$CanonicalTempRoot
    )

    $tempRoot = Get-FrameworkHydrationCanonicalTempRoot `
        -TempPath $CanonicalTempRoot
    $task = [IO.Path]::GetFullPath($TaskRoot).TrimEnd('\', '/')
    $parent = [IO.Path]::GetDirectoryName($task)
    $leaf = [IO.Path]::GetFileName($task)
    if ($parent -cne $tempRoot -or
        [string]::IsNullOrWhiteSpace($leaf) -or
        -not $leaf.StartsWith(
            'Framework-IndexPreservingLfsHydration-',
            [StringComparison]::Ordinal)) {
        throw "TaskRoot 必须是规范化系统 Temp 的直接任务子目录：$task。"
    }
    if ([IO.File]::Exists($task)) {
        throw "TaskRoot 不得是文件：$task。"
    }
    if ([IO.Directory]::Exists($task)) {
        Assert-FrameworkHydrationPathChainWithoutReparse `
            -Root $tempRoot `
            -Path $task `
            -RequireLeaf
    }
}

function New-FrameworkHydrationTaskRoot {
    [CmdletBinding()]
    param()

    $tempRoot = Get-FrameworkHydrationCanonicalTempRoot
    if (-not [IO.Directory]::Exists($tempRoot)) {
        throw "规范化系统 Temp 根不存在：$tempRoot。"
    }
    $leaf = 'Framework-IndexPreservingLfsHydration-' +
        [Guid]::NewGuid().ToString('D')
    $taskRoot = [IO.Path]::Combine($tempRoot, $leaf)
    Assert-FrameworkHydrationTaskRootBoundary `
        -TaskRoot $taskRoot `
        -CanonicalTempRoot $tempRoot
    $null = [IO.Directory]::CreateDirectory($taskRoot)
    Assert-FrameworkHydrationTaskRootBoundary `
        -TaskRoot $taskRoot `
        -CanonicalTempRoot $tempRoot
    return $taskRoot
}

function Assert-FrameworkHydrationTreeWithoutReparse {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root
    )

    $rootPath = [IO.Path]::GetFullPath($Root)
    if (-not [IO.Directory]::Exists($rootPath)) {
        throw "reparse 审计根目录不存在：$rootPath。"
    }
    $pending = [Collections.Generic.Stack[string]]::new()
    $pending.Push($rootPath)
    while ($pending.Count -gt 0) {
        $current = $pending.Pop()
        $currentAttributes = [IO.File]::GetAttributes($current)
        if (($currentAttributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "目录树不得包含 reparse point：$current。"
        }
        foreach ($entry in [IO.DirectoryInfo]::new($current).EnumerateFileSystemInfos()) {
            if (($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "目录树不得包含 reparse point：$($entry.FullName)。"
            }
            if (($entry.Attributes -band [IO.FileAttributes]::Directory) -ne 0) {
                $pending.Push($entry.FullName)
            }
        }
    }
}

function Remove-FrameworkHydrationTaskRoot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$TaskRoot
    )

    $tempRoot = Get-FrameworkHydrationCanonicalTempRoot
    Assert-FrameworkHydrationTaskRootBoundary `
        -TaskRoot $TaskRoot `
        -CanonicalTempRoot $tempRoot
    if (-not [IO.Directory]::Exists($TaskRoot)) {
        return
    }
    Assert-FrameworkHydrationTreeWithoutReparse -Root $TaskRoot
    [IO.Directory]::Delete($TaskRoot, $true)
    if ([IO.File]::Exists($TaskRoot) -or [IO.Directory]::Exists($TaskRoot)) {
        throw "TaskRoot 清理后仍存在：$TaskRoot。"
    }
}

function Assert-FrameworkHydrationSameVolume {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Paths
    )

    if ($Paths.Count -lt 2) {
        throw '同卷检查至少需要两个路径。'
    }
    $volume = [IO.Path]::GetPathRoot([IO.Path]::GetFullPath($Paths[0]))
    if ([string]::IsNullOrWhiteSpace($volume)) {
        throw "无法解析路径卷：$($Paths[0])。"
    }
    foreach ($path in $Paths) {
        if ([string]::IsNullOrWhiteSpace($path)) {
            throw '同卷检查路径不得为空。'
        }
        $candidateVolume = [IO.Path]::GetPathRoot(
            [IO.Path]::GetFullPath($path))
        if (-not $candidateVolume.Equals(
                $volume,
                [StringComparison]::OrdinalIgnoreCase)) {
            throw "File.Replace 路径必须位于同一卷：$($Paths -join '；')。"
        }
    }
}

function Invoke-FrameworkHydrationForwardReplacement {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$SourcePath,

        [Parameter(Mandatory = $true)]
        [string]$DestinationPath,

        [Parameter(Mandatory = $true)]
        [string]$BackupPath,

        [Parameter(Mandatory = $true)]
        [string]$RelativePath
    )

    if ([string]::IsNullOrWhiteSpace($SourcePath) -or
        [string]::IsNullOrWhiteSpace($DestinationPath) -or
        [string]::IsNullOrWhiteSpace($BackupPath)) {
        throw '前向 File.Replace 的 source、destination、backup 均不得为空。'
    }
    Assert-FrameworkHydrationSameVolume -Paths @(
        $SourcePath,
        $DestinationPath,
        $BackupPath)
    if (-not [IO.File]::Exists($SourcePath) -or
        -not [IO.File]::Exists($DestinationPath)) {
        throw "前向 File.Replace 的 source 或 destination 不存在：$RelativePath。"
    }
    if ([IO.File]::Exists($BackupPath) -or
        [IO.Directory]::Exists($BackupPath)) {
        throw "前向 File.Replace 的 backup 必须预先不存在：$BackupPath。"
    }
    [IO.File]::Replace(
        $SourcePath,
        $DestinationPath,
        $BackupPath,
        $true)
    return [pscustomobject]@{
        RelativePath = $RelativePath
        DestinationPath = $DestinationPath
        BackupPath = $BackupPath
        DiscardPath = $null
    }
}

function Invoke-FrameworkHydrationRollbackReplacement {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Replacement,

        [Parameter(Mandatory = $true)]
        [string]$DiscardPath
    )

    $backupPath = [string]$Replacement.BackupPath
    $destinationPath = [string]$Replacement.DestinationPath
    if ([string]::IsNullOrWhiteSpace($backupPath) -or
        [string]::IsNullOrWhiteSpace($destinationPath) -or
        [string]::IsNullOrWhiteSpace($DiscardPath)) {
        throw '逆序回滚的 backup、destination、discard 均不得为空。'
    }
    Assert-FrameworkHydrationSameVolume -Paths @(
        $backupPath,
        $destinationPath,
        $DiscardPath)
    if (-not [IO.File]::Exists($backupPath) -or
        -not [IO.File]::Exists($destinationPath)) {
        throw "逆序回滚的 backup 或 destination 不存在：$($Replacement.RelativePath)。"
    }
    if ([IO.File]::Exists($DiscardPath) -or
        [IO.Directory]::Exists($DiscardPath)) {
        throw "逆序回滚的 discard 必须预先不存在：$DiscardPath。"
    }
    [IO.File]::Replace(
        $backupPath,
        $destinationPath,
        $DiscardPath,
        $true)
    $Replacement.DiscardPath = $DiscardPath
}

function Remove-FrameworkHydrationTransactionFiles {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [object[]]$Replacements
    )

    foreach ($replacement in $Replacements) {
        foreach ($path in @(
                [string]$replacement.BackupPath,
                [string]$replacement.DiscardPath)) {
            if ([string]::IsNullOrWhiteSpace($path)) {
                continue
            }
            if ([IO.Directory]::Exists($path)) {
                throw "事务清理目标不得是目录：$path。"
            }
            if ([IO.File]::Exists($path)) {
                [IO.File]::Delete($path)
            }
        }
    }
}

function ConvertFrom-FrameworkHydrationLsTreeBytes {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$Bytes
    )

    if ($Bytes.Length -eq 0) {
        return @()
    }
    $records = [Collections.Generic.List[object]]::new()
    $start = 0
    for ($index = 0; $index -lt $Bytes.Length; $index++) {
        if ($Bytes[$index] -ne 0) {
            continue
        }
        if ($index -eq $start) {
            throw 'ls-tree -z 输出包含空记录。'
        }
        $length = $index - $start
        $recordBytes = [byte[]]::new($length)
        [Array]::Copy($Bytes, $start, $recordBytes, 0, $length)
        $recordText = ConvertFrom-FrameworkHydrationUtf8Bytes `
            -Bytes $recordBytes `
            -Description 'ls-tree 记录'
        $tabIndex = $recordText.IndexOf([char]9)
        if ($tabIndex -le 0 -or $tabIndex -eq $recordText.Length - 1) {
            throw "ls-tree 记录缺少元数据或路径：$recordText。"
        }
        $metadata = $recordText.Substring(0, $tabIndex)
        $path = $recordText.Substring($tabIndex + 1)
        $match = [regex]::Match(
            $metadata,
            '\A([0-7]{6}) ([a-z]+) ([0-9a-f]{40,64}) +([0-9]+|-)\z',
            [Text.RegularExpressions.RegexOptions]::CultureInvariant)
        if (-not $match.Success -or [string]::IsNullOrEmpty($path)) {
            throw "ls-tree 记录格式无效：$recordText。"
        }
        $size = $null
        if ($match.Groups[4].Value -cne '-') {
            [long]$parsedSize = 0
            if (-not [long]::TryParse(
                    $match.Groups[4].Value,
                    [Globalization.NumberStyles]::None,
                    [Globalization.CultureInfo]::InvariantCulture,
                    [ref]$parsedSize)) {
                throw "ls-tree size 无效：$recordText。"
            }
            $size = $parsedSize
        }
        $records.Add([pscustomobject]@{
                Mode = $match.Groups[1].Value
                Type = $match.Groups[2].Value
                ObjectId = $match.Groups[3].Value
                Size = $size
                Path = $path
            })
        $start = $index + 1
    }
    if ($start -ne $Bytes.Length) {
        throw 'ls-tree -z 输出缺少末尾 NUL。'
    }
    return @($records.ToArray())
}

function Get-FrameworkHydrationLfsPointerMetadata {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$Bytes
    )

    if ($Bytes.Length -eq 0 -or $Bytes.Length -gt 512) {
        return $null
    }
    try {
        $text = [Text.UTF8Encoding]::new($false, $true).GetString($Bytes)
    }
    catch [Text.DecoderFallbackException] {
        return $null
    }
    $match = [regex]::Match(
        $text,
        '\Aversion https://git-lfs.github.com/spec/v1\noid sha256:([0-9a-f]{64})\nsize ([0-9]+)\n\z',
        [Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) {
        return $null
    }
    [long]$size = 0
    if (-not [long]::TryParse(
            $match.Groups[2].Value,
            [Globalization.NumberStyles]::None,
            [Globalization.CultureInfo]::InvariantCulture,
            [ref]$size)) {
        return $null
    }
    return [pscustomobject]@{
        Oid = $match.Groups[1].Value
        Size = $size
    }
}

function Get-FrameworkHydrationFileIdentity {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    if (-not [IO.File]::Exists($Path)) {
        throw "身份文件不存在：$Path。"
    }
    $item = Get-Item -LiteralPath $Path -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        throw "身份文件不得是 reparse point：$Path。"
    }
    return [pscustomobject]@{
        Path = [IO.Path]::GetFullPath($Path)
        Length = [long]$item.Length
        LastWriteTimeUtcTicks = [long]$item.LastWriteTimeUtc.Ticks
        LastWriteTimeUtc = $item.LastWriteTimeUtc.ToString('O')
        Sha256 = Get-FrameworkHydrationFileSha256 -Path $Path
    }
}

function Get-FrameworkHydrationHooksIdentity {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$HooksRoot
    )

    if (-not [IO.Directory]::Exists($HooksRoot)) {
        throw "hooks 目录不存在：$HooksRoot。"
    }
    Assert-FrameworkHydrationPathChainWithoutReparse `
        -Root $HooksRoot `
        -Path $HooksRoot `
        -RequireLeaf
    $files = @(Get-ChildItem -LiteralPath $HooksRoot -File -Force |
            Sort-Object -Property Name)
    $builder = [Text.StringBuilder]::new()
    [long]$totalLength = 0
    foreach ($file in $files) {
        if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "hook 不得是 reparse point：$($file.FullName)。"
        }
        $sha256 = Get-FrameworkHydrationFileSha256 -Path $file.FullName
        $null = $builder.Append($file.Name).Append('|').Append(
            [long]$file.Length).Append('|').Append($sha256).Append([char]10)
        $totalLength += [long]$file.Length
    }
    $manifestBytes = [Text.UTF8Encoding]::new($false).GetBytes(
        $builder.ToString())
    return [pscustomobject]@{
        Path = [IO.Path]::GetFullPath($HooksRoot)
        Count = $files.Count
        Length = $totalLength
        ManifestSha256 = Get-FrameworkHydrationBytesSha256 `
            -Bytes $manifestBytes
    }
}

function Get-FrameworkHydrationRepositoryControlIdentity {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string]$GitPath
    )

    $indexResult = Invoke-FrameworkHydrationGitReadOnly `
        -GitPath $GitPath `
        -ProjectRoot $ProjectRoot `
        -ArgumentList @(
            'rev-parse',
            '--path-format=absolute',
            '--git-path',
            'index')
    if ($indexResult.ExitCode -ne 0) {
        throw "真实 index 路径读取失败：$($indexResult.Stderr)"
    }
    $indexPath = (ConvertFrom-FrameworkHydrationUtf8Bytes `
            -Bytes $indexResult.Stdout `
            -Description '真实 index 路径').Trim()
    $indexPath = [IO.Path]::GetFullPath($indexPath)

    $commonResult = Invoke-FrameworkHydrationGitReadOnly `
        -GitPath $GitPath `
        -ProjectRoot $ProjectRoot `
        -ArgumentList @(
            'rev-parse',
            '--path-format=absolute',
            '--git-common-dir')
    if ($commonResult.ExitCode -ne 0) {
        throw "Git common dir 读取失败：$($commonResult.Stderr)"
    }
    $commonRoot = (ConvertFrom-FrameworkHydrationUtf8Bytes `
            -Bytes $commonResult.Stdout `
            -Description 'Git common dir').Trim()
    $commonRoot = [IO.Path]::GetFullPath($commonRoot)
    $configPath = [IO.Path]::Combine($commonRoot, 'config')
    $hooksRoot = [IO.Path]::Combine($commonRoot, 'hooks')

    return [pscustomobject]@{
        Index = Get-FrameworkHydrationFileIdentity -Path $indexPath
        Config = Get-FrameworkHydrationFileIdentity -Path $configPath
        Hooks = Get-FrameworkHydrationHooksIdentity -HooksRoot $hooksRoot
        IndexLockExists = (
            [IO.File]::Exists($indexPath + '.lock') -or
            [IO.Directory]::Exists($indexPath + '.lock'))
    }
}

function Assert-FrameworkHydrationControlIdentityEqual {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [pscustomobject]$Before,

        [Parameter(Mandatory = $true)]
        [pscustomobject]$After,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $equal =
        [string]$Before.Index.Path -ceq [string]$After.Index.Path -and
        [long]$Before.Index.Length -eq [long]$After.Index.Length -and
        [long]$Before.Index.LastWriteTimeUtcTicks -eq
            [long]$After.Index.LastWriteTimeUtcTicks -and
        [string]$Before.Index.Sha256 -ceq [string]$After.Index.Sha256 -and
        [string]$Before.Config.Path -ceq [string]$After.Config.Path -and
        [long]$Before.Config.Length -eq [long]$After.Config.Length -and
        [long]$Before.Config.LastWriteTimeUtcTicks -eq
            [long]$After.Config.LastWriteTimeUtcTicks -and
        [string]$Before.Config.Sha256 -ceq [string]$After.Config.Sha256 -and
        [string]$Before.Hooks.Path -ceq [string]$After.Hooks.Path -and
        [int]$Before.Hooks.Count -eq [int]$After.Hooks.Count -and
        [long]$Before.Hooks.Length -eq [long]$After.Hooks.Length -and
        [string]$Before.Hooks.ManifestSha256 -ceq
            [string]$After.Hooks.ManifestSha256 -and
        -not [bool]$Before.IndexLockExists -and
        -not [bool]$After.IndexLockExists
    if (-not $equal) {
        throw "$Description 的 index/config/hooks 身份发生漂移。"
    }
}

function Get-FrameworkHydrationHelperEntries {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string]$GitPath,

        [Parameter(Mandatory = $true)]
        [string]$FrozenRelativePath
    )

    $contractsPath = [IO.Path]::Combine(
        $ProjectRoot,
        'Tools',
        'CI',
        'FrameworkPathContracts.ps1')
    if (-not [IO.File]::Exists($contractsPath)) {
        throw "共享路径合同不存在：$contractsPath。"
    }
    . $contractsPath
    $excluded = @(Get-FrameworkFrozenGitStatusExcludedRelativePaths)
    if ($excluded.Count -ne 1 -or
        $excluded[0] -cne $FrozenRelativePath) {
        throw "冻结排除路径必须唯一且精确：$FrozenRelativePath。"
    }

    $oldPath = [Environment]::GetEnvironmentVariable(
        'PATH',
        [EnvironmentVariableTarget]::Process)
    try {
        [Environment]::SetEnvironmentVariable(
            'PATH',
            [IO.Path]::GetDirectoryName($GitPath),
            [EnvironmentVariableTarget]::Process)
        $helperArguments = @{
            ProjectRoot = $ProjectRoot
            UntrackedFiles = 'all'
            ExcludedRelativePaths = $excluded
        }
        $entries = @(Get-FrameworkGitStatus @helperArguments)
    }
    finally {
        [Environment]::SetEnvironmentVariable(
            'PATH',
            $oldPath,
            [EnvironmentVariableTarget]::Process)
    }
    return @($entries)
}

function Assert-FrameworkHydrationExecutableIdentities {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string]$GitPath,

        [Parameter(Mandatory = $true)]
        [string]$GitLfsPath
    )

    $gitItem = Get-Item -LiteralPath $GitPath -Force
    $gitSha256 = Get-FrameworkHydrationFileSha256 -Path $GitPath
    $gitVersionResult = Invoke-FrameworkHydrationProcessBytes `
        -FilePath $GitPath `
        -ArgumentList @('--version') `
        -WorkingDirectory $ProjectRoot `
        -InputBytes ([byte[]]::new(0)) `
        -Environment @{
            GIT_OPTIONAL_LOCKS = '0'
            GIT_TERMINAL_PROMPT = '0'
        } `
        -ClearGitEnvironment
    $gitVersion = (ConvertFrom-FrameworkHydrationUtf8Bytes `
            -Bytes $gitVersionResult.Stdout `
            -Description 'Git 版本').Trim()
    if ($gitVersionResult.ExitCode -ne 0 -or
        $gitItem.Length -ne 46968 -or
        $gitSha256 -cne
            'f668c4ba88417ecdf29470b3af92d576a701cc0f76dd083b13d032f4b3f1f247' -or
        $gitVersion -cne 'git version 2.47.1.windows.1') {
        throw '冻结 Git 身份不符合合同。'
    }

    $gitLfsItem = Get-Item -LiteralPath $GitLfsPath -Force
    $gitLfsSha256 = Get-FrameworkHydrationFileSha256 -Path $GitLfsPath
    $gitLfsVersionResult = Invoke-FrameworkHydrationProcessBytes `
        -FilePath $GitLfsPath `
        -ArgumentList @('version') `
        -WorkingDirectory $ProjectRoot `
        -InputBytes ([byte[]]::new(0)) `
        -Environment @{
            PATH = [IO.Path]::GetDirectoryName($GitPath)
        } `
        -ClearGitEnvironment
    $gitLfsVersion = (ConvertFrom-FrameworkHydrationUtf8Bytes `
            -Bytes $gitLfsVersionResult.Stdout `
            -Description 'Git LFS 版本').Trim()
    if ($gitLfsVersionResult.ExitCode -ne 0 -or
        $gitLfsSha256 -cne
            '690f49b6aaa4d9dd707e08419d18f11ac2cb18051aa6779a6badff7d7c4ee95a' -or
        -not $gitLfsVersion.StartsWith(
            'git-lfs/3.7.1 ',
            [StringComparison]::Ordinal)) {
        throw '便携 Git LFS 身份不符合合同。'
    }

    return [pscustomobject]@{
        GitLength = [long]$gitItem.Length
        GitSha256 = $gitSha256
        GitVersion = $gitVersion
        GitLfsLength = [long]$gitLfsItem.Length
        GitLfsSha256 = $gitLfsSha256
        GitLfsVersion = $gitLfsVersion
    }
}

function Get-FrameworkHydrationPointerManifest {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string]$GitPath,

        [Parameter(Mandatory = $true)]
        [string]$FrozenRelativePath,

        [Parameter(Mandatory = $true)]
        [int]$ExpectedPointerPathCount,

        [Parameter(Mandatory = $true)]
        [int]$ExpectedUniqueOidCount,

        [Parameter(Mandatory = $true)]
        [long]$ExpectedEntityByteCount
    )

    $treeResult = Invoke-FrameworkHydrationGitReadOnly `
        -GitPath $GitPath `
        -ProjectRoot $ProjectRoot `
        -ArgumentList @(
            'ls-tree',
            '-r',
            '-l',
            '--full-tree',
            '-z',
            'HEAD')
    if ($treeResult.ExitCode -ne 0) {
        throw "HEAD tree 读取失败：$($treeResult.Stderr)"
    }
    $treeRecords = @(ConvertFrom-FrameworkHydrationLsTreeBytes `
            -Bytes $treeResult.Stdout)
    $entries = [Collections.Generic.List[object]]::new()
    $uniqueOids = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    [long]$entityBytes = 0
    [int]$frozenTreeSkips = 0
    [int]$smallBlobReads = 0
    foreach ($treeRecord in $treeRecords) {
        if ([string]$treeRecord.Path -ceq $FrozenRelativePath) {
            $frozenTreeSkips++
            continue
        }
        if ([string]$treeRecord.Type -cne 'blob' -or
            $null -eq $treeRecord.Size -or
            [long]$treeRecord.Size -le 0 -or
            [long]$treeRecord.Size -gt 512) {
            continue
        }

        $blobResult = Invoke-FrameworkHydrationGitReadOnly `
            -GitPath $GitPath `
            -ProjectRoot $ProjectRoot `
            -ArgumentList @(
                'cat-file',
                'blob',
                ('HEAD:' + [string]$treeRecord.Path))
        if ($blobResult.ExitCode -ne 0) {
            throw "HEAD blob 读取失败：$($treeRecord.Path)；$($blobResult.Stderr)"
        }
        $smallBlobReads++
        if ($blobResult.Stdout.Length -ne [long]$treeRecord.Size) {
            throw "HEAD blob 长度与 ls-tree 不一致：$($treeRecord.Path)。"
        }
        $pointer = Get-FrameworkHydrationLfsPointerMetadata `
            -Bytes $blobResult.Stdout
        if ($null -eq $pointer) {
            continue
        }
        $entries.Add([pscustomobject]@{
                RelativePath = [string]$treeRecord.Path
                Oid = [string]$pointer.Oid
                Size = [long]$pointer.Size
                PointerBytes = [byte[]]$blobResult.Stdout
                StagePath = $null
            })
        $null = $uniqueOids.Add([string]$pointer.Oid)
        $entityBytes += [long]$pointer.Size
    }

    if ($frozenTreeSkips -ne 1 -or
        $entries.Count -ne $ExpectedPointerPathCount -or
        $uniqueOids.Count -ne $ExpectedUniqueOidCount -or
        $entityBytes -ne $ExpectedEntityByteCount) {
        throw "LFS pointer 清单不符：paths=$($entries.Count)，oids=$($uniqueOids.Count)，bytes=$entityBytes，frozenSkips=$frozenTreeSkips。"
    }
    return [pscustomobject]@{
        Entries = @($entries.ToArray())
        PointerPathCount = $entries.Count
        UniqueOidCount = $uniqueOids.Count
        EntityByteCount = $entityBytes
        FrozenTreeSkips = $frozenTreeSkips
        FrozenContentAccess = 0
        SmallBlobReads = $smallBlobReads
    }
}

function Test-FrameworkHydrationEntityFile {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [long]$ExpectedLength,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedOid,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    if (-not [IO.File]::Exists($Path)) {
        throw "$Description 不存在：$Path。"
    }
    $item = Get-Item -LiteralPath $Path -Force
    if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 -or
        [long]$item.Length -ne $ExpectedLength) {
        throw "$Description 的类型或长度不符：$Path。"
    }
    $sha256 = Get-FrameworkHydrationFileSha256 -Path $Path
    if ($sha256 -cne $ExpectedOid) {
        throw "$Description 的 SHA-256/OID 不符：$Path。"
    }
    return $true
}

function Assert-FrameworkHydrationSharedObjects {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [object[]]$Entries,

        [Parameter(Mandatory = $true)]
        [string]$SharedLfsStorage
    )

    $byOid = @{}
    foreach ($entry in $Entries) {
        $oid = [string]$entry.Oid
        $size = [long]$entry.Size
        if ($byOid.ContainsKey($oid) -and [long]$byOid[$oid] -ne $size) {
            throw "同一 LFS OID 的 pointer size 不一致：$oid。"
        }
        $byOid[$oid] = $size
    }
    foreach ($oid in @($byOid.Keys | Sort-Object)) {
        $relativeObjectPath = [IO.Path]::Combine(
            'objects',
            $oid.Substring(0, 2),
            $oid.Substring(2, 2),
            $oid).Replace('\', '/')
        $objectPath = Resolve-FrameworkHydrationContainedPath `
            -Root $SharedLfsStorage `
            -RelativePath $relativeObjectPath
        Assert-FrameworkHydrationPathChainWithoutReparse `
            -Root $SharedLfsStorage `
            -Path $objectPath `
            -RequireLeaf
        $null = Test-FrameworkHydrationEntityFile `
            -Path $objectPath `
            -ExpectedLength ([long]$byOid[$oid]) `
            -ExpectedOid $oid `
            -Description '共享 LFS 对象'
    }
    return $byOid.Count
}

function New-FrameworkHydrationTemporaryRepository {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$TaskRoot,

        [Parameter(Mandatory = $true)]
        [string]$GitPath,

        [Parameter(Mandatory = $true)]
        [string]$SharedLfsStorage
    )

    $repositoryRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $TaskRoot `
        -RelativePath 'transport-repository'
    $initResult = Invoke-FrameworkHydrationProcessBytes `
        -FilePath $GitPath `
        -ArgumentList @(
            '-C',
            $TaskRoot,
            'init',
            '--quiet',
            $repositoryRoot) `
        -WorkingDirectory $TaskRoot `
        -InputBytes ([byte[]]::new(0)) `
        -Environment @{
            GIT_OPTIONAL_LOCKS = '0'
            GIT_TERMINAL_PROMPT = '0'
        } `
        -ClearGitEnvironment
    if ($initResult.ExitCode -ne 0) {
        throw "临时 Git 仓库初始化失败：$($initResult.Stderr)"
    }
    Assert-FrameworkHydrationPathChainWithoutReparse `
        -Root $TaskRoot `
        -Path $repositoryRoot `
        -RequireLeaf

    $configResult = Invoke-FrameworkHydrationProcessBytes `
        -FilePath $GitPath `
        -ArgumentList @(
            '-C',
            $repositoryRoot,
            'config',
            '--local',
            'lfs.storage',
            $SharedLfsStorage) `
        -WorkingDirectory $repositoryRoot `
        -InputBytes ([byte[]]::new(0)) `
        -Environment @{
            GIT_OPTIONAL_LOCKS = '0'
            GIT_TERMINAL_PROMPT = '0'
        } `
        -ClearGitEnvironment
    if ($configResult.ExitCode -ne 0) {
        throw "临时仓库 local lfs.storage 配置失败：$($configResult.Stderr)"
    }

    $verifyResult = Invoke-FrameworkHydrationProcessBytes `
        -FilePath $GitPath `
        -ArgumentList @(
            '-C',
            $repositoryRoot,
            'config',
            '--local',
            '--get-all',
            'lfs.storage') `
        -WorkingDirectory $repositoryRoot `
        -InputBytes ([byte[]]::new(0)) `
        -Environment @{
            GIT_OPTIONAL_LOCKS = '0'
            GIT_TERMINAL_PROMPT = '0'
        } `
        -ClearGitEnvironment
    $configuredStorage = (ConvertFrom-FrameworkHydrationUtf8Bytes `
            -Bytes $verifyResult.Stdout `
            -Description '临时仓库 lfs.storage').Trim()
    if ($verifyResult.ExitCode -ne 0 -or
        [IO.Path]::GetFullPath($configuredStorage) -cne
            [IO.Path]::GetFullPath($SharedLfsStorage)) {
        throw '临时仓库 local lfs.storage 验证失败。'
    }
    return $repositoryRoot
}

function New-FrameworkHydrationStagingFiles {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [object[]]$Entries,

        [Parameter(Mandatory = $true)]
        [string]$TaskRoot,

        [Parameter(Mandatory = $true)]
        [string]$RepositoryRoot,

        [Parameter(Mandatory = $true)]
        [string]$GitPath,

        [Parameter(Mandatory = $true)]
        [string]$GitLfsPath
    )

    $stagingRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $TaskRoot `
        -RelativePath 'staging'
    $null = [IO.Directory]::CreateDirectory($stagingRoot)
    Assert-FrameworkHydrationPathChainWithoutReparse `
        -Root $TaskRoot `
        -Path $stagingRoot `
        -RequireLeaf
    [int]$smudgeCount = 0
    [int]$stagingCount = 0
    foreach ($entry in $Entries) {
        $stagePath = New-FrameworkHydrationContainedParentDirectory `
            -Root $stagingRoot `
            -RelativePath ([string]$entry.RelativePath)
        $smudgeOutput = @(Invoke-FrameworkHydrationProcessToFile `
                -FilePath $GitLfsPath `
                -ArgumentList @(
                    'smudge',
                    '--',
                    [string]$entry.RelativePath) `
                -WorkingDirectory $RepositoryRoot `
                -InputBytes ([byte[]]$entry.PointerBytes) `
                -OutputPath $stagePath `
                -Environment @{
                    PATH = [IO.Path]::GetDirectoryName($GitPath)
                    GIT_OPTIONAL_LOCKS = '0'
                    GIT_TERMINAL_PROMPT = '0'
                } `
                -ClearGitEnvironment)
        if ($smudgeOutput.Count -ne 0) {
            throw "smudge to-file 成功流必须为 0：$($entry.RelativePath)。"
        }
        $smudgeCount++
        $null = Test-FrameworkHydrationEntityFile `
            -Path $stagePath `
            -ExpectedLength ([long]$entry.Size) `
            -ExpectedOid ([string]$entry.Oid) `
            -Description '隔离 staging 实体'
        $entry.StagePath = $stagePath
        $stagingCount++
    }
    return [pscustomobject]@{
        StagingRoot = $stagingRoot
        SmudgeCount = $smudgeCount
        StagingCount = $stagingCount
    }
}

function Test-FrameworkHydrationWorkingPointer {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [byte[]]$ExpectedPointerBytes
    )

    if (-not [IO.File]::Exists($Path)) {
        return $false
    }
    [byte[]]$actualBytes = [IO.File]::ReadAllBytes($Path)
    return Test-FrameworkHydrationBytesEqual `
        -Left $actualBytes `
        -Right $ExpectedPointerBytes
}

function New-FrameworkHydrationFailureException {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message,

        [Parameter(Mandatory = $true)]
        [ValidateSet('未修改', '已完整回滚', '不完整回滚')]
        [string]$State,

        [Parameter(Mandatory = $true)]
        [bool]$PreserveTemp,

        [AllowNull()]
        [Exception]$InnerException
    )

    $exception = if ($null -eq $InnerException) {
        [InvalidOperationException]::new($Message)
    }
    else {
        [InvalidOperationException]::new($Message, $InnerException)
    }
    $exception.Data['FrameworkHydrationFailureState'] = $State
    $exception.Data['FrameworkHydrationPreserveTemp'] = $PreserveTemp
    return $exception
}

function Invoke-FrameworkHydrationWorktreeTransaction {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [object[]]$Entries,

        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string]$TaskRoot,

        [Parameter(Mandatory = $true)]
        [string]$GitPath,

        [Parameter(Mandatory = $true)]
        [string]$FrozenRelativePath,

        [Parameter(Mandatory = $true)]
        [pscustomobject]$ControlBefore
    )

    $backupRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $TaskRoot `
        -RelativePath 'hydrator-backup'
    $discardRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $TaskRoot `
        -RelativePath 'hydrator-discard'
    $null = [IO.Directory]::CreateDirectory($backupRoot)
    $null = [IO.Directory]::CreateDirectory($discardRoot)
    Assert-FrameworkHydrationPathChainWithoutReparse `
        -Root $TaskRoot `
        -Path $backupRoot `
        -RequireLeaf
    Assert-FrameworkHydrationPathChainWithoutReparse `
        -Root $TaskRoot `
        -Path $discardRoot `
        -RequireLeaf

    $replacements = [Collections.Generic.List[object]]::new()
    [int]$workingReads = 0
    $indexLock = [IO.FileStream]::new(
        [string]$ControlBefore.Index.Path,
        [IO.FileMode]::Open,
        [IO.FileAccess]::Read,
        [IO.FileShare]::Read)
    try {
        $controlAtLock = Get-FrameworkHydrationRepositoryControlIdentity `
            -ProjectRoot $ProjectRoot `
            -GitPath $GitPath
        Assert-FrameworkHydrationControlIdentityEqual `
            -Before $ControlBefore `
            -After $controlAtLock `
            -Description '进入工作树事务前'
        $helperBefore = @(Get-FrameworkHydrationHelperEntries `
                -ProjectRoot $ProjectRoot `
                -GitPath $GitPath `
                -FrozenRelativePath $FrozenRelativePath)
        if ($helperBefore.Count -ne 0) {
            throw "工作树事务前 helper 非零：$($helperBefore -join '；')"
        }

        foreach ($entry in $Entries) {
            $destinationPath = Resolve-FrameworkHydrationContainedPath `
                -Root $ProjectRoot `
                -RelativePath ([string]$entry.RelativePath)
            Assert-FrameworkHydrationPathChainWithoutReparse `
                -Root $ProjectRoot `
                -Path $destinationPath `
                -RequireLeaf
            if (-not (Test-FrameworkHydrationWorkingPointer `
                    -Path $destinationPath `
                    -ExpectedPointerBytes ([byte[]]$entry.PointerBytes))) {
                throw "工作文件不是 HEAD 原始 pointer：$($entry.RelativePath)。"
            }
            $workingReads++
        }

        try {
            foreach ($entry in $Entries) {
                $destinationPath = Resolve-FrameworkHydrationContainedPath `
                    -Root $ProjectRoot `
                    -RelativePath ([string]$entry.RelativePath)
                $backupPath = New-FrameworkHydrationContainedParentDirectory `
                    -Root $backupRoot `
                    -RelativePath ([string]$entry.RelativePath)
                $discardPath = New-FrameworkHydrationContainedParentDirectory `
                    -Root $discardRoot `
                    -RelativePath ([string]$entry.RelativePath)
                $replacement = Invoke-FrameworkHydrationForwardReplacement `
                    -SourcePath ([string]$entry.StagePath) `
                    -DestinationPath $destinationPath `
                    -BackupPath $backupPath `
                    -RelativePath ([string]$entry.RelativePath)
                $replacement | Add-Member `
                    -NotePropertyName Oid `
                    -NotePropertyValue ([string]$entry.Oid)
                $replacement | Add-Member `
                    -NotePropertyName Size `
                    -NotePropertyValue ([long]$entry.Size)
                $replacement | Add-Member `
                    -NotePropertyName PointerBytes `
                    -NotePropertyValue ([byte[]]$entry.PointerBytes)
                $replacement | Add-Member `
                    -NotePropertyName PlannedDiscardPath `
                    -NotePropertyValue $discardPath
                $replacements.Add($replacement)
            }

            foreach ($replacement in $replacements) {
                $null = Test-FrameworkHydrationEntityFile `
                    -Path ([string]$replacement.DestinationPath) `
                    -ExpectedLength ([long]$replacement.Size) `
                    -ExpectedOid ([string]$replacement.Oid) `
                    -Description '水合后的工作实体'
            }
            $helperAfter = @(Get-FrameworkHydrationHelperEntries `
                    -ProjectRoot $ProjectRoot `
                    -GitPath $GitPath `
                    -FrozenRelativePath $FrozenRelativePath)
            if ($helperAfter.Count -ne 0) {
                throw "水合后的 helper 非零：$($helperAfter -join '；')"
            }
            $controlAfter = Get-FrameworkHydrationRepositoryControlIdentity `
                -ProjectRoot $ProjectRoot `
                -GitPath $GitPath
            Assert-FrameworkHydrationControlIdentityEqual `
                -Before $ControlBefore `
                -After $controlAfter `
                -Description '水合成功后'
            Remove-FrameworkHydrationTransactionFiles `
                -Replacements @($replacements.ToArray())
            foreach ($replacement in $replacements) {
                if ([IO.File]::Exists([string]$replacement.BackupPath) -or
                    [IO.File]::Exists([string]$replacement.DiscardPath)) {
                    throw "成功门后 backup/discard 未清零：$($replacement.RelativePath)。"
                }
            }
            return [pscustomobject]@{
                ReplacementCount = $replacements.Count
                RollbackCount = 0
                WorkingReadCount = $workingReads
                HelperBefore = $helperBefore.Count
                HelperAfter = $helperAfter.Count
                ControlAfter = $controlAfter
            }
        }
        catch {
            $forwardException = $_.Exception
            if ($replacements.Count -eq 0) {
                throw (New-FrameworkHydrationFailureException `
                        -Message '水合事务在修改工作树前失败。' `
                        -State '未修改' `
                        -PreserveTemp $false `
                        -InnerException $forwardException)
            }

            $rollbackErrors = [Collections.Generic.List[string]]::new()
            for ($index = $replacements.Count - 1; $index -ge 0; $index--) {
                $replacement = $replacements[$index]
                try {
                    Invoke-FrameworkHydrationRollbackReplacement `
                        -Replacement $replacement `
                        -DiscardPath ([string]$replacement.PlannedDiscardPath)
                }
                catch {
                    $rollbackErrors.Add(
                        "$($replacement.RelativePath)：$($_.Exception.Message)")
                }
            }

            foreach ($replacement in $replacements) {
                try {
                    if (-not (Test-FrameworkHydrationWorkingPointer `
                            -Path ([string]$replacement.DestinationPath) `
                            -ExpectedPointerBytes ([byte[]]$replacement.PointerBytes))) {
                        throw 'destination 未恢复 pointer 原始字节。'
                    }
                    if ([IO.File]::Exists([string]$replacement.BackupPath)) {
                        throw 'backup 未被回滚消费。'
                    }
                    $null = Test-FrameworkHydrationEntityFile `
                        -Path ([string]$replacement.DiscardPath) `
                        -ExpectedLength ([long]$replacement.Size) `
                        -ExpectedOid ([string]$replacement.Oid) `
                        -Description '回滚 discard 实体'
                }
                catch {
                    $rollbackErrors.Add(
                        "$($replacement.RelativePath)：$($_.Exception.Message)")
                }
            }
            try {
                $helperAfterRollback = @(Get-FrameworkHydrationHelperEntries `
                        -ProjectRoot $ProjectRoot `
                        -GitPath $GitPath `
                        -FrozenRelativePath $FrozenRelativePath)
                if ($helperAfterRollback.Count -ne 0) {
                    throw "回滚后 helper 非零：$($helperAfterRollback -join '；')"
                }
                $controlAfterRollback =
                    Get-FrameworkHydrationRepositoryControlIdentity `
                        -ProjectRoot $ProjectRoot `
                        -GitPath $GitPath
                Assert-FrameworkHydrationControlIdentityEqual `
                    -Before $ControlBefore `
                    -After $controlAfterRollback `
                    -Description '回滚后'
            }
            catch {
                $rollbackErrors.Add($_.Exception.Message)
            }

            if ($rollbackErrors.Count -eq 0) {
                Remove-FrameworkHydrationTransactionFiles `
                    -Replacements @($replacements.ToArray())
                throw (New-FrameworkHydrationFailureException `
                        -Message '水合事务失败，但已在同一 index 锁内完整回滚。' `
                        -State '已完整回滚' `
                        -PreserveTemp $false `
                        -InnerException $forwardException)
            }
            throw (New-FrameworkHydrationFailureException `
                    -Message ("水合事务失败且回滚不完整：" +
                        ($rollbackErrors -join ' | ')) `
                    -State '不完整回滚' `
                    -PreserveTemp $true `
                    -InnerException $forwardException)
        }
    }
    finally {
        $indexLock.Dispose()
    }
}

function Get-FrameworkHydrationValidatedContext {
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
        [int]$ExpectedPointerPathCount,

        [Parameter(Mandatory = $true)]
        [int]$ExpectedUniqueOidCount,

        [Parameter(Mandatory = $true)]
        [long]$ExpectedEntityByteCount
    )

    foreach ($path in @($ProjectRoot, $GitPath, $GitLfsPath, $SharedLfsStorage)) {
        if ([string]::IsNullOrWhiteSpace($path) -or
            $path.IndexOf([char]0) -ge 0 -or
            -not [IO.Path]::IsPathFullyQualified($path)) {
            throw "所有入口路径必须是非空完整路径：$path。"
        }
    }
    $project = [IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\', '/')
    $git = [IO.Path]::GetFullPath($GitPath)
    $gitLfs = [IO.Path]::GetFullPath($GitLfsPath)
    $sharedStorage = [IO.Path]::GetFullPath(
        $SharedLfsStorage).TrimEnd('\', '/')
    if (-not [IO.Directory]::Exists($project) -or
        -not [IO.Directory]::Exists($sharedStorage) -or
        -not [IO.File]::Exists($git) -or
        -not [IO.File]::Exists($gitLfs)) {
        throw '入口项目、工具或共享 LFS 存储不存在。'
    }
    if ($ExpectedHead -cnotmatch '\A[0-9a-f]{40}\z') {
        throw "ExpectedHead 必须是 40 位小写提交：$ExpectedHead。"
    }
    if ($ExpectedPointerPathCount -le 0 -or
        $ExpectedUniqueOidCount -le 0 -or
        $ExpectedEntityByteCount -le 0) {
        throw '预期 pointer/OID/实体字节计数必须为正数。'
    }
    $null = Resolve-FrameworkHydrationContainedPath `
        -Root $project `
        -RelativePath $FrozenRelativePath
    Assert-FrameworkHydrationPathChainWithoutReparse `
        -Root $sharedStorage `
        -Path $sharedStorage `
        -RequireLeaf

    $toolIdentity = Assert-FrameworkHydrationExecutableIdentities `
        -ProjectRoot $project `
        -GitPath $git `
        -GitLfsPath $gitLfs
    $headResult = Invoke-FrameworkHydrationGitReadOnly `
        -GitPath $git `
        -ProjectRoot $project `
        -ArgumentList @('rev-parse', '--verify', 'HEAD')
    $head = (ConvertFrom-FrameworkHydrationUtf8Bytes `
            -Bytes $headResult.Stdout `
            -Description 'HEAD').Trim()
    if ($headResult.ExitCode -ne 0 -or $head -cne $ExpectedHead) {
        throw "HEAD 不符合 ExpectedHead：$head。"
    }

    $helperEntries = @(Get-FrameworkHydrationHelperEntries `
            -ProjectRoot $project `
            -GitPath $git `
            -FrozenRelativePath $FrozenRelativePath)
    if ($helperEntries.Count -ne 0) {
        throw "冻结排除 helper 非零：$($helperEntries -join '；')"
    }
    $controlIdentity = Get-FrameworkHydrationRepositoryControlIdentity `
        -ProjectRoot $project `
        -GitPath $git
    if ($controlIdentity.IndexLockExists -or
        $controlIdentity.Hooks.Count -ne 18) {
        throw "真实 Git 控制面不符：indexLock=$($controlIdentity.IndexLockExists)，hooks=$($controlIdentity.Hooks.Count)。"
    }

    $tempRoot = Get-FrameworkHydrationCanonicalTempRoot
    $plannedTaskRoot = [IO.Path]::Combine(
        $tempRoot,
        'Framework-IndexPreservingLfsHydration-' +
            [Guid]::NewGuid().ToString('D'))
    Assert-FrameworkHydrationTaskRootBoundary `
        -TaskRoot $plannedTaskRoot `
        -CanonicalTempRoot $tempRoot
    if ([IO.File]::Exists($plannedTaskRoot) -or
        [IO.Directory]::Exists($plannedTaskRoot)) {
        throw "计划 TaskRoot 必须不存在：$plannedTaskRoot。"
    }

    return [pscustomobject]@{
        ProjectRoot = $project
        GitPath = $git
        GitLfsPath = $gitLfs
        SharedLfsStorage = $sharedStorage
        ExpectedHead = $ExpectedHead
        FrozenRelativePath = $FrozenRelativePath
        ExpectedPointerPathCount = $ExpectedPointerPathCount
        ExpectedUniqueOidCount = $ExpectedUniqueOidCount
        ExpectedEntityByteCount = $ExpectedEntityByteCount
        ToolIdentity = $toolIdentity
        ControlIdentity = $controlIdentity
        HelperCount = $helperEntries.Count
        CanonicalTempRoot = $tempRoot
        PlannedTaskRoot = $plannedTaskRoot
    }
}

function Invoke-FrameworkIndexPreservingLfsHydrationCore {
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
        [int]$ExpectedPointerPathCount,

        [Parameter(Mandatory = $true)]
        [int]$ExpectedUniqueOidCount,

        [Parameter(Mandatory = $true)]
        [long]$ExpectedEntityByteCount,

        [switch]$PreflightOnly
    )

    $context = Get-FrameworkHydrationValidatedContext `
        -ProjectRoot $ProjectRoot `
        -GitPath $GitPath `
        -GitLfsPath $GitLfsPath `
        -SharedLfsStorage $SharedLfsStorage `
        -ExpectedHead $ExpectedHead `
        -FrozenRelativePath $FrozenRelativePath `
        -ExpectedPointerPathCount $ExpectedPointerPathCount `
        -ExpectedUniqueOidCount $ExpectedUniqueOidCount `
        -ExpectedEntityByteCount $ExpectedEntityByteCount

    if ($PreflightOnly) {
        return [pscustomobject]@{
            Mode = 'Preflight'
            Context = $context
            PointerPathCount = 0
            UniqueOidCount = 0
            EntityByteCount = 0
            SmudgeCount = 0
            StagingCount = 0
            ReplacementCount = 0
            RollbackCount = 0
            IndexLockCount = 0
            WorkingReadCount = 0
            FrozenTreeSkips = 0
            FrozenContentAccess = 0
            TempCleaned = 1
        }
    }

    $taskRoot = $null
    $preserveTemp = $false
    try {
        $taskRoot = New-FrameworkHydrationTaskRoot
        $manifest = Get-FrameworkHydrationPointerManifest `
            -ProjectRoot $context.ProjectRoot `
            -GitPath $context.GitPath `
            -FrozenRelativePath $context.FrozenRelativePath `
            -ExpectedPointerPathCount $context.ExpectedPointerPathCount `
            -ExpectedUniqueOidCount $context.ExpectedUniqueOidCount `
            -ExpectedEntityByteCount $context.ExpectedEntityByteCount
        $sharedObjectCount = Assert-FrameworkHydrationSharedObjects `
            -Entries $manifest.Entries `
            -SharedLfsStorage $context.SharedLfsStorage
        if ($sharedObjectCount -ne $context.ExpectedUniqueOidCount) {
            throw "共享对象计数不符：$sharedObjectCount。"
        }
        $repositoryRoot = New-FrameworkHydrationTemporaryRepository `
            -TaskRoot $taskRoot `
            -GitPath $context.GitPath `
            -SharedLfsStorage $context.SharedLfsStorage
        $staging = New-FrameworkHydrationStagingFiles `
            -Entries $manifest.Entries `
            -TaskRoot $taskRoot `
            -RepositoryRoot $repositoryRoot `
            -GitPath $context.GitPath `
            -GitLfsPath $context.GitLfsPath
        if ($staging.SmudgeCount -ne $context.ExpectedPointerPathCount -or
            $staging.StagingCount -ne $context.ExpectedPointerPathCount) {
            throw 'smudge 或 staging 计数未达到冻结值。'
        }

        $controlBeforeTransaction =
            Get-FrameworkHydrationRepositoryControlIdentity `
                -ProjectRoot $context.ProjectRoot `
                -GitPath $context.GitPath
        Assert-FrameworkHydrationControlIdentityEqual `
            -Before $context.ControlIdentity `
            -After $controlBeforeTransaction `
            -Description '工作树事务前'
        $transaction = Invoke-FrameworkHydrationWorktreeTransaction `
            -Entries $manifest.Entries `
            -ProjectRoot $context.ProjectRoot `
            -TaskRoot $taskRoot `
            -GitPath $context.GitPath `
            -FrozenRelativePath $context.FrozenRelativePath `
            -ControlBefore $controlBeforeTransaction
        $controlAfter = $transaction.ControlAfter
        try {
            Remove-FrameworkHydrationTaskRoot -TaskRoot $taskRoot
        }
        catch {
            throw (New-FrameworkHydrationFailureException `
                    -Message '工作树水合已通过终验，但 Temp 清理失败且 backup 已删除，无法完整回滚。' `
                    -State '不完整回滚' `
                    -PreserveTemp $true `
                    -InnerException $_.Exception)
        }
        $taskRoot = $null
        return [pscustomobject]@{
            Mode = 'Hydration'
            Context = $context
            PointerPathCount = $manifest.PointerPathCount
            UniqueOidCount = $manifest.UniqueOidCount
            EntityByteCount = $manifest.EntityByteCount
            SharedObjectCount = $sharedObjectCount
            SmallBlobReads = $manifest.SmallBlobReads
            SmudgeCount = $staging.SmudgeCount
            StagingCount = $staging.StagingCount
            ReplacementCount = $transaction.ReplacementCount
            RollbackCount = $transaction.RollbackCount
            IndexLockCount = 1
            WorkingReadCount = $transaction.WorkingReadCount
            HelperBefore = $transaction.HelperBefore
            HelperAfter = $transaction.HelperAfter
            FrozenTreeSkips = $manifest.FrozenTreeSkips
            FrozenContentAccess = $manifest.FrozenContentAccess
            RemainingPointerCount = 0
            ControlBefore = $controlBeforeTransaction
            ControlAfter = $controlAfter
            TempCleaned = 1
        }
    }
    catch {
        $failureException = $_.Exception
        $failureState = if ($failureException.Data.Contains(
                'FrameworkHydrationFailureState')) {
            [string]$failureException.Data['FrameworkHydrationFailureState']
        }
        else {
            '未修改'
        }
        $preserveTemp = if ($failureException.Data.Contains(
                'FrameworkHydrationPreserveTemp')) {
            [bool]$failureException.Data['FrameworkHydrationPreserveTemp']
        }
        else {
            $false
        }
        if (-not $preserveTemp -and
            -not [string]::IsNullOrWhiteSpace($taskRoot) -and
            [IO.Directory]::Exists($taskRoot)) {
            Remove-FrameworkHydrationTaskRoot -TaskRoot $taskRoot
        }
        $wrapped = New-FrameworkHydrationFailureException `
            -Message ("索引保持 LFS 水合失败，状态=$failureState；原因=" +
                $failureException.Message) `
            -State $failureState `
            -PreserveTemp $preserveTemp `
            -InnerException $failureException
        if ($preserveTemp -and
            -not [string]::IsNullOrWhiteSpace($taskRoot)) {
            $wrapped.Data['FrameworkHydrationTaskRoot'] = $taskRoot
        }
        throw $wrapped
    }
}

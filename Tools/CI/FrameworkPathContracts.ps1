function Get-SafeRelativePath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$FullPath,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $root = [IO.Path]::GetFullPath($RootPath)
    $full = [IO.Path]::GetFullPath($FullPath)
    $relative = [IO.Path]::GetRelativePath($root, $full)
    $canonical = $relative.Replace('\', '/')
    if ([IO.Path]::IsPathRooted($relative) -or
        $canonical -ceq '.' -or
        $canonical -ceq '..' -or
        $canonical.StartsWith('../', [StringComparison]::Ordinal)) {
        throw "$Description 不在允许根目录内：$full；根目录：$root。"
    }

    return $canonical
}

function Assert-PathInsideRoot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$CandidatePath,

        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $candidate = [IO.Path]::GetFullPath($CandidatePath)
    [void](Get-SafeRelativePath `
            -RootPath $RootPath `
            -FullPath $candidate `
            -Description $Description)
    return $candidate
}

function Get-FrameworkFrozenGitStatusExcludedRelativePaths {
    [CmdletBinding()]
    param()

    return @('Assets/TextMesh Pro/Fonts/LiberationSans.ttf')
}

function Get-FrameworkGitStatus {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [ValidateSet('normal', 'all', 'no')]
        [string]$UntrackedFiles,

        [Parameter(Mandatory = $true)]
        [AllowNull()]
        [AllowEmptyCollection()]
        [AllowEmptyString()]
        [string[]]$ExcludedRelativePaths
    )

    if ([string]::IsNullOrWhiteSpace($ProjectRoot) -or
        $ProjectRoot.IndexOf([char]0) -ge 0) {
        throw 'Git 状态根目录不得为空或包含 NUL。'
    }

    try {
        $project = [IO.Path]::GetFullPath($ProjectRoot).TrimEnd('\', '/')
    }
    catch {
        throw "Git 状态根目录无效：$ProjectRoot。"
    }
    if (-not (Test-Path -LiteralPath $project -PathType Container)) {
        throw "Git 状态根目录不存在：$project。"
    }
    $project = (Resolve-Path -LiteralPath $project).Path.TrimEnd('\', '/')
    if (-not (Test-Path -LiteralPath (Join-Path $project '.git'))) {
        throw "Git 状态根目录必须精确指向工作树根目录：$project。"
    }
    if ($null -eq $ExcludedRelativePaths -or $ExcludedRelativePaths.Count -eq 0) {
        throw 'Git 状态排除路径清单不得为空。'
    }

    $excludedPathSet = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    $normalizedExcludedPaths = [Collections.Generic.List[string]]::new()
    foreach ($excludedRelativePath in $ExcludedRelativePaths) {
        if ([string]::IsNullOrWhiteSpace($excludedRelativePath) -or
            $excludedRelativePath.IndexOf([char]0) -ge 0) {
            throw 'Git 状态排除路径不得为空或包含 NUL。'
        }

        $normalizedExcludedPath = $excludedRelativePath.Replace('\', '/')
        $segments = @($normalizedExcludedPath.Split('/'))
        if ([IO.Path]::IsPathRooted($excludedRelativePath) -or
            [IO.Path]::IsPathRooted($normalizedExcludedPath) -or
            $segments.Count -eq 0 -or
            @($segments | Where-Object {
                    [string]::IsNullOrWhiteSpace($_) -or $_ -ceq '.' -or $_ -ceq '..'
                }).Count -ne 0) {
            throw "Git 状态排除路径必须是规范的仓库内相对路径：$excludedRelativePath。"
        }
        if (-not $excludedPathSet.Add($normalizedExcludedPath)) {
            throw "Git 状态排除路径重复：$normalizedExcludedPath。"
        }
        $normalizedExcludedPaths.Add($normalizedExcludedPath)
    }

    $processInfo = [Diagnostics.ProcessStartInfo]::new()
    $processInfo.FileName = 'git'
    $processInfo.UseShellExecute = $false
    $processInfo.CreateNoWindow = $true
    $processInfo.RedirectStandardOutput = $true
    $processInfo.RedirectStandardError = $true
    $processInfo.StandardOutputEncoding = [Text.UTF8Encoding]::new($false)
    $processInfo.StandardErrorEncoding = [Text.UTF8Encoding]::new($false)
    $inheritedGitEnvironmentNames = @($processInfo.Environment.Keys | Where-Object {
            ([string]$_).StartsWith('GIT_', [StringComparison]::OrdinalIgnoreCase)
        })
    foreach ($inheritedGitEnvironmentName in $inheritedGitEnvironmentNames) {
        [void]$processInfo.Environment.Remove([string]$inheritedGitEnvironmentName)
    }
    $processInfo.Environment['GIT_OPTIONAL_LOCKS'] = '0'
    foreach ($argument in @(
            '-C',
            $project,
            'status',
            '--porcelain=v1',
            "--untracked-files=$UntrackedFiles",
            '--',
            '.')) {
        [void]$processInfo.ArgumentList.Add($argument)
    }
    foreach ($normalizedExcludedPath in $normalizedExcludedPaths) {
        [void]$processInfo.ArgumentList.Add(
            ":(top,literal,exclude)$normalizedExcludedPath")
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $processInfo
    try {
        if (-not $process.Start()) {
            throw '无法启动 Git 状态进程。'
        }
        $standardOutputTask = $process.StandardOutput.ReadToEndAsync()
        $standardErrorTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        $standardOutput = $standardOutputTask.GetAwaiter().GetResult()
        $standardError = $standardErrorTask.GetAwaiter().GetResult()
        if ($process.ExitCode -ne 0) {
            throw "Git 状态读取失败，退出码：$($process.ExitCode)；$standardError"
        }
    }
    finally {
        $process.Dispose()
    }

    return @($standardOutput -split '\r?\n' | Where-Object { $_ -cne '' })
}

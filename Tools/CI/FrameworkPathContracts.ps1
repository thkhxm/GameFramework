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

function Invoke-FrameworkGitReadOnlyProcess {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,

        [switch]$BinaryOutput
    )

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
    [void]$processInfo.ArgumentList.Add('-C')
    [void]$processInfo.ArgumentList.Add($ProjectRoot)
    foreach ($argument in $Arguments) {
        [void]$processInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $processInfo
    $standardOutputMemory = if ($BinaryOutput) {
        [IO.MemoryStream]::new()
    }
    else {
        $null
    }
    try {
        if (-not $process.Start()) {
            throw '无法启动 Git 只读进程。'
        }
        $standardOutputTask = if ($BinaryOutput) {
            $process.StandardOutput.BaseStream.CopyToAsync($standardOutputMemory)
        }
        else {
            $process.StandardOutput.ReadToEndAsync()
        }
        $standardErrorTask = $process.StandardError.ReadToEndAsync()
        $process.WaitForExit()
        if ($BinaryOutput) {
            $null = $standardOutputTask.GetAwaiter().GetResult()
            [byte[]]$standardOutput = $standardOutputMemory.ToArray()
        }
        else {
            [string]$standardOutput = $standardOutputTask.GetAwaiter().GetResult()
        }
        $standardError = $standardErrorTask.GetAwaiter().GetResult()
        return [pscustomobject]@{
            ExitCode = $process.ExitCode
            StandardOutput = $standardOutput
            StandardError = $standardError
        }
    }
    finally {
        if ($null -ne $standardOutputMemory) {
            $standardOutputMemory.Dispose()
        }
        $process.Dispose()
    }
}

function ConvertFrom-FrameworkGitPorcelainV1ZeroBytes {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [byte[]]$Bytes
    )

    if ($Bytes.Length -eq 0) {
        return @()
    }

    $tokens = [Collections.Generic.List[byte[]]]::new()
    $tokenStart = 0
    for ($index = 0; $index -lt $Bytes.Length; $index++) {
        if ($Bytes[$index] -ne 0) {
            continue
        }

        $tokenLength = $index - $tokenStart
        if ($tokenLength -eq 0) {
            throw 'Git porcelain v1 -z 输出包含空路径字段。'
        }
        $token = [byte[]]::new($tokenLength)
        [Array]::Copy($Bytes, $tokenStart, $token, 0, $tokenLength)
        $tokens.Add($token)
        $tokenStart = $index + 1
    }
    if ($tokenStart -ne $Bytes.Length) {
        throw 'Git porcelain v1 -z 输出缺少末尾 NUL。'
    }

    $strictUtf8 = [Text.UTF8Encoding]::new($false, $true)
    $entries = [Collections.Generic.List[object]]::new()
    $tokenIndex = 0
    while ($tokenIndex -lt $tokens.Count) {
        $recordToken = $tokens[$tokenIndex]
        $tokenIndex++
        if ($recordToken.Length -lt 4 -or $recordToken[2] -ne 0x20) {
            throw 'Git porcelain v1 -z 状态记录缺少 XY 与路径分隔。'
        }

        try {
            $statusCode = [Text.Encoding]::ASCII.GetString($recordToken, 0, 2)
            $path = $strictUtf8.GetString($recordToken, 3, $recordToken.Length - 3)
        }
        catch [Text.DecoderFallbackException] {
            throw 'Git porcelain v1 -z 路径不是合法 UTF-8。'
        }
        if ([string]::IsNullOrEmpty($path)) {
            throw 'Git porcelain v1 -z 状态记录包含空路径。'
        }

        $originalPath = $null
        if ($statusCode.IndexOf('R') -ge 0 -or $statusCode.IndexOf('C') -ge 0) {
            if ($tokenIndex -ge $tokens.Count) {
                throw 'Git porcelain v1 -z 重命名或复制记录缺少原路径。'
            }
            try {
                $originalPath = $strictUtf8.GetString($tokens[$tokenIndex])
            }
            catch [Text.DecoderFallbackException] {
                throw 'Git porcelain v1 -z 原路径不是合法 UTF-8。'
            }
            $tokenIndex++
            if ([string]::IsNullOrEmpty($originalPath)) {
                throw 'Git porcelain v1 -z 重命名或复制记录包含空原路径。'
            }
        }

        $entries.Add([pscustomobject]@{
                statusCode = $statusCode
                path = $path
                originalPath = $originalPath
            })
    }

    return @($entries.ToArray())
}

function ConvertTo-FrameworkGitStatusDisplayPath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $builder = [Text.StringBuilder]::new()
    $requiresQuotes = $false
    foreach ($character in $Path.ToCharArray()) {
        switch ([int]$character) {
            0x09 {
                [void]$builder.Append('\t')
                $requiresQuotes = $true
                continue
            }
            0x0A {
                [void]$builder.Append('\n')
                $requiresQuotes = $true
                continue
            }
            0x0D {
                [void]$builder.Append('\r')
                $requiresQuotes = $true
                continue
            }
            0x22 {
                [void]$builder.Append('\"')
                $requiresQuotes = $true
                continue
            }
            0x5C {
                [void]$builder.Append('\\')
                $requiresQuotes = $true
                continue
            }
        }

        if ([char]::IsControl($character)) {
            [void]$builder.Append(('\u{0:x4}' -f [int]$character))
            $requiresQuotes = $true
            continue
        }
        if ([char]::IsWhiteSpace($character)) {
            $requiresQuotes = $true
        }
        [void]$builder.Append($character)
    }

    if ($requiresQuotes) {
        return '"' + $builder.ToString() + '"'
    }
    return $builder.ToString()
}

function Get-FrameworkGitLfsPointerMetadata {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [byte[]]$Bytes
    )

    if ($Bytes.Length -eq 0 -or $Bytes.Length -gt 512) {
        return $null
    }
    try {
        $pointerText = [Text.UTF8Encoding]::new($false, $true).GetString($Bytes)
    }
    catch [Text.DecoderFallbackException] {
        return $null
    }

    $pointerMatch = [regex]::Match(
        $pointerText,
        '\Aversion https://git-lfs.github.com/spec/v1\noid sha256:([0-9a-f]{64})\nsize ([0-9]+)\n\z',
        [Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $pointerMatch.Success) {
        return $null
    }

    $size = [long]0
    if (-not [long]::TryParse(
            $pointerMatch.Groups[2].Value,
            [Globalization.NumberStyles]::None,
            [Globalization.CultureInfo]::InvariantCulture,
            [ref]$size)) {
        return $null
    }

    return [pscustomobject]@{
        oid = $pointerMatch.Groups[1].Value
        size = $size
    }
}

function Test-FrameworkGitLfsHydratedEntity {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot,

        [Parameter(Mandatory = $true)]
        [string]$RelativePath
    )

    try {
        $nativeRelativePath = $RelativePath.Replace(
            '/',
            [IO.Path]::DirectorySeparatorChar)
        $fullPath = [IO.Path]::GetFullPath(
            [IO.Path]::Combine($ProjectRoot, $nativeRelativePath))
        $projectPrefix = $ProjectRoot.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
        if (-not $fullPath.StartsWith(
                $projectPrefix,
                [StringComparison]::OrdinalIgnoreCase) -or
            -not [IO.File]::Exists($fullPath)) {
            return $false
        }
        $attributes = [IO.File]::GetAttributes($fullPath)
        if (($attributes -band [IO.FileAttributes]::Directory) -ne 0 -or
            ($attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            return $false
        }

        $headObject = "HEAD:$RelativePath"
        $headSizeResult = Invoke-FrameworkGitReadOnlyProcess `
            -ProjectRoot $ProjectRoot `
            -Arguments @('cat-file', '-s', $headObject)
        if ($headSizeResult.ExitCode -ne 0) {
            return $false
        }
        $headSize = [long]0
        if (-not [long]::TryParse(
                ([string]$headSizeResult.StandardOutput).Trim(),
                [Globalization.NumberStyles]::None,
                [Globalization.CultureInfo]::InvariantCulture,
                [ref]$headSize) -or
            $headSize -le 0 -or
            $headSize -gt 512) {
            return $false
        }

        $headBlobResult = Invoke-FrameworkGitReadOnlyProcess `
            -ProjectRoot $ProjectRoot `
            -Arguments @('cat-file', 'blob', $headObject) `
            -BinaryOutput
        if ($headBlobResult.ExitCode -ne 0 -or
            $headBlobResult.StandardOutput.Length -ne $headSize) {
            return $false
        }
        $pointer = Get-FrameworkGitLfsPointerMetadata `
            -Bytes $headBlobResult.StandardOutput
        if ($null -eq $pointer) {
            return $false
        }

        $fileItem = Get-Item -LiteralPath $fullPath -Force
        if ([long]$fileItem.Length -ne [long]$pointer.size) {
            return $false
        }
        $sha256 = [Security.Cryptography.SHA256]::Create()
        $stream = [IO.FileStream]::new(
            $fullPath,
            [IO.FileMode]::Open,
            [IO.FileAccess]::Read,
            [IO.FileShare]::ReadWrite -bor [IO.FileShare]::Delete)
        try {
            $actualSha256 = [Convert]::ToHexString(
                $sha256.ComputeHash($stream)
            ).ToLowerInvariant()
        }
        finally {
            $stream.Dispose()
            $sha256.Dispose()
        }
        return $actualSha256 -ceq [string]$pointer.oid
    }
    catch {
        return $false
    }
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

    $statusArguments = [Collections.Generic.List[string]]::new()
    foreach ($argument in @(
            'status',
            '--porcelain=v1',
            '-z',
            "--untracked-files=$UntrackedFiles",
            '--',
            '.')) {
        $statusArguments.Add($argument)
    }
    foreach ($normalizedExcludedPath in $normalizedExcludedPaths) {
        $statusArguments.Add(
            ":(top,literal,exclude)$normalizedExcludedPath")
    }

    $statusResult = Invoke-FrameworkGitReadOnlyProcess `
        -ProjectRoot $project `
        -Arguments $statusArguments.ToArray() `
        -BinaryOutput
    if ($statusResult.ExitCode -ne 0) {
        throw "Git 状态读取失败，退出码：$($statusResult.ExitCode)；$($statusResult.StandardError)"
    }

    $statusEntries = @(ConvertFrom-FrameworkGitPorcelainV1ZeroBytes `
            -Bytes $statusResult.StandardOutput)
    $statusLines = [Collections.Generic.List[string]]::new()
    foreach ($statusEntry in $statusEntries) {
        if ($excludedPathSet.Contains([string]$statusEntry.path) -or
            ($null -ne $statusEntry.originalPath -and
                $excludedPathSet.Contains([string]$statusEntry.originalPath))) {
            continue
        }

        if ([string]$statusEntry.statusCode -ceq ' M' -and
            $null -eq $statusEntry.originalPath -and
            (Test-FrameworkGitLfsHydratedEntity `
                -ProjectRoot $project `
                -RelativePath ([string]$statusEntry.path))) {
            continue
        }

        $displayPath = ConvertTo-FrameworkGitStatusDisplayPath `
            -Path ([string]$statusEntry.path)
        if ($null -ne $statusEntry.originalPath) {
            $displayOriginalPath = ConvertTo-FrameworkGitStatusDisplayPath `
                -Path ([string]$statusEntry.originalPath)
            $statusLines.Add(
                "$($statusEntry.statusCode) $displayOriginalPath -> $displayPath")
        }
        else {
            $statusLines.Add("$($statusEntry.statusCode) $displayPath")
        }
    }

    return @($statusLines.ToArray())
}

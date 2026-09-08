[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [Parameter(Mandatory = $true)]
    [string]$ArchivePath,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 128)]
    [string]$BuildNumber,

    [Parameter(Mandatory = $true)]
    [ValidateLength(1, 128)]
    [string]$PackageVersion,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string]$SourceRevision,

    [string]$RollbackDirectory,

    [string]$ReportPath
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$pathContractScript = Join-Path $PSScriptRoot '..\CI\FrameworkPathContracts.ps1'
if (-not (Test-Path -LiteralPath $pathContractScript -PathType Leaf)) {
    throw "Development Windows 归档回滚缺少路径契约：$pathContractScript。"
}
. $pathContractScript
$frozenGitStatusExcludedRelativePaths = @(
    Get-FrameworkFrozenGitStatusExcludedRelativePaths)

function Get-RequiredProperty {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$Name,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $property = $Value.PSObject.Properties[$Name]
    if ($null -eq $property) {
        throw "$Description 缺少必需字段 $Name。"
    }
    return $property.Value
}

function Get-CanonicalArchivePath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Description,

        [switch]$AllowDirectory
    )

    if ([string]::IsNullOrWhiteSpace($Path) -or $Path.IndexOf([char]0) -ge 0) {
        throw "$Description 为空或包含 NUL。"
    }
    $canonical = $Path.Replace('\', '/')
    $isDirectory = $canonical.EndsWith('/', [StringComparison]::Ordinal)
    if ($isDirectory) {
        if (-not $AllowDirectory) {
            throw "$Description 不能是目录：$canonical。"
        }
        $canonical = $canonical.TrimEnd('/')
    }
    if ([string]::IsNullOrWhiteSpace($canonical) -or
        $canonical.StartsWith('/', [StringComparison]::Ordinal) -or
        [IO.Path]::IsPathRooted($canonical) -or
        $canonical.Contains(':')) {
        throw "$Description 不是安全相对路径：$Path。"
    }
    $segments = @($canonical.Split('/'))
    if ($segments.Count -eq 0 -or
        @($segments | Where-Object {
                [string]::IsNullOrWhiteSpace($_) -or $_ -ceq '.' -or $_ -ceq '..'
            }).Count -ne 0) {
        throw "$Description 包含空段、当前目录或父目录：$Path。"
    }
    return $canonical
}

function Get-ResolvedProjectPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$ProjectRoot
    )

    if ([IO.Path]::IsPathRooted($Path)) {
        return [IO.Path]::GetFullPath($Path)
    }
    return [IO.Path]::GetFullPath((Join-Path $ProjectRoot $Path))
}

function Read-JsonFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    try {
        return Get-Content -LiteralPath $Path -Raw -Encoding UTF8 |
            ConvertFrom-Json -Depth 32
    }
    catch {
        throw "$Description 不是有效 JSON：$($_.Exception.Message)"
    }
}

function Assert-TextIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$Name,

        [Parameter(Mandatory = $true)]
        [string]$Expected,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $actual = [string](Get-RequiredProperty `
            -Value $Value `
            -Name $Name `
            -Description $Description)
    if ($actual -cne $Expected) {
        throw "$Description 的 $Name 不匹配：期望 $Expected，实际 $actual。"
    }
}

function Assert-ExtractedClosure {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [object[]]$FileRecords,

        [Parameter(Mandatory = $true)]
        [string]$ManifestSha256
    )

    $expectedPaths = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    foreach ($record in $FileRecords) {
        $relativePath = [string](Get-RequiredProperty `
                -Value $record `
                -Name 'path' `
                -Description '归档文件记录')
        [void]$expectedPaths.Add($relativePath)
        $fullPath = Join-Path $RootPath ($relativePath.Replace('/', '\'))
        if (-not (Test-Path -LiteralPath $fullPath -PathType Leaf)) {
            throw "隔离回滚目录缺少清单文件：$relativePath。"
        }
        $item = Get-Item -LiteralPath $fullPath
        $expectedBytes = [int64](Get-RequiredProperty `
                -Value $record `
                -Name 'bytes' `
                -Description "归档文件记录 $relativePath")
        $expectedHash = [string](Get-RequiredProperty `
                -Value $record `
                -Name 'sha256' `
                -Description "归档文件记录 $relativePath")
        $actualHash = (Get-FileHash -LiteralPath $fullPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($item.Length -ne $expectedBytes -or $actualHash -cne $expectedHash) {
            throw "隔离回滚文件与清单不一致：$relativePath。"
        }
    }

    $manifestPath = Join-Path $RootPath 'archive-manifest.json'
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        throw '隔离回滚目录缺少 archive-manifest.json。'
    }
    $actualManifestHash = (Get-FileHash `
            -LiteralPath $manifestPath `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualManifestHash -cne $ManifestSha256) {
        throw '隔离回滚目录中的 archive-manifest.json 与 ZIP 原始条目不一致。'
    }
    [void]$expectedPaths.Add('archive-manifest.json')

    $actualFiles = @(Get-ChildItem -LiteralPath $RootPath -File -Recurse -Force)
    if ($actualFiles.Count -ne $expectedPaths.Count) {
        throw "隔离回滚文件数量不匹配：期望 $($expectedPaths.Count)，实际 $($actualFiles.Count)。"
    }
    foreach ($file in $actualFiles) {
        $relative = Get-SafeRelativePath `
            -RootPath $RootPath `
            -FullPath $file.FullName `
            -Description '隔离回滚实际文件'
        if (-not $expectedPaths.Contains($relative)) {
            throw "隔离回滚目录包含清单外文件：$relative。"
        }
        if (($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "隔离回滚目录包含重解析文件：$relative。"
        }
    }
    $reparseDirectory = Get-ChildItem -LiteralPath $RootPath -Directory -Recurse -Force |
        Where-Object { ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0 } |
        Select-Object -First 1
    if ($null -ne $reparseDirectory) {
        throw "隔离回滚目录包含重解析目录：$($reparseDirectory.FullName)。"
    }
}

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path.TrimEnd('\')
$gitRoot = (& git -C $resolvedProject rev-parse --show-toplevel).Trim()
if ($LASTEXITCODE -ne 0 -or
    -not [string]::Equals(
        [IO.Path]::GetFullPath($gitRoot).TrimEnd('\'),
        $resolvedProject,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Development Windows 归档回滚必须在项目 Git 根目录执行。'
}
$headRevision = (& git -C $resolvedProject rev-parse HEAD).Trim().ToLowerInvariant()
if ($LASTEXITCODE -ne 0 -or $headRevision -cne $SourceRevision) {
    throw "当前 HEAD 与回滚期望修订不一致：期望 $SourceRevision，实际 $headRevision。"
}

$archiveRoot = Join-Path $resolvedProject 'Artifacts\Archives'
$archiveCandidate = Get-ResolvedProjectPath -Path $ArchivePath -ProjectRoot $resolvedProject
$archiveCandidate = Assert-PathInsideRoot `
    -CandidatePath $archiveCandidate `
    -RootPath $archiveRoot `
    -Description 'Development Windows 正式归档'
if (-not (Test-Path -LiteralPath $archiveCandidate -PathType Leaf)) {
    throw "Development Windows 正式归档不存在：$archiveCandidate。"
}
$resolvedArchive = (Resolve-Path -LiteralPath $archiveCandidate).Path
if ([IO.Path]::GetFileName($resolvedArchive) -cne 'development-windows.zip') {
    throw "Development Windows 正式归档文件名不正确：$resolvedArchive。"
}

$rollbackRootBase = Join-Path $resolvedProject 'Artifacts\ArchiveRollback'
$rollbackCandidate = if ([string]::IsNullOrWhiteSpace($RollbackDirectory)) {
    Join-Path $rollbackRootBase "$BuildNumber\development-windows"
}
else {
    Get-ResolvedProjectPath -Path $RollbackDirectory -ProjectRoot $resolvedProject
}
$resolvedRollback = Assert-PathInsideRoot `
    -CandidatePath $rollbackCandidate `
    -RootPath $rollbackRootBase `
    -Description 'Development Windows 隔离回滚目录'
if (Test-Path -LiteralPath $resolvedRollback) {
    throw "隔离回滚目录已存在，为避免混入旧证据而拒绝覆盖：$resolvedRollback。"
}

$reportRootBase = Join-Path $resolvedProject 'Artifacts\ArchiveValidation'
$reportCandidate = if ([string]::IsNullOrWhiteSpace($ReportPath)) {
    Join-Path $reportRootBase "$BuildNumber\development-windows-rollback.json"
}
else {
    Get-ResolvedProjectPath -Path $ReportPath -ProjectRoot $resolvedProject
}
$resolvedReport = Assert-PathInsideRoot `
    -CandidatePath $reportCandidate `
    -RootPath $reportRootBase `
    -Description 'Development Windows 回滚验证报告'
if (Test-Path -LiteralPath $resolvedReport) {
    throw "回滚验证报告已存在，为避免覆盖历史证据而拒绝继续：$resolvedReport。"
}
$reportDirectory = Split-Path -Parent $resolvedReport
New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
$smokeTranscriptPath = Join-Path $reportDirectory 'development-windows-rollback-smoke.log'
if (Test-Path -LiteralPath $smokeTranscriptPath) {
    throw "回滚冒烟调用日志已存在，为避免覆盖历史证据而拒绝继续：$smokeTranscriptPath。"
}
$smokeRootBase = Join-Path $resolvedProject 'Artifacts\ArchiveRollbackSmoke'
$smokeRootCandidate = Join-Path $smokeRootBase $BuildNumber
$resolvedSmokeRoot = Assert-PathInsideRoot `
    -CandidatePath $smokeRootCandidate `
    -RootPath $smokeRootBase `
    -Description 'Development Windows 回滚冒烟隔离根目录'
if ($resolvedSmokeRoot -match '\s') {
    throw "回滚冒烟隔离根目录不能包含空白字符：$resolvedSmokeRoot。"
}
if (Test-Path -LiteralPath $resolvedSmokeRoot) {
    throw "回滚冒烟隔离根目录已存在，为避免混入旧日志而拒绝继续：$resolvedSmokeRoot。"
}

$archiveItem = Get-Item -LiteralPath $resolvedArchive
$archiveSha256Before = (Get-FileHash `
        -LiteralPath $resolvedArchive `
        -Algorithm SHA256).Hash.ToLowerInvariant()
$archiveObject = [IO.Compression.ZipFile]::OpenRead($resolvedArchive)
try {
    $entryRecords = [Collections.Generic.List[object]]::new()
    $caseSensitivePaths = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    $caseInsensitivePaths = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $archiveObject.Entries) {
        $isDirectory = [string]::IsNullOrEmpty($entry.Name)
        $canonical = Get-CanonicalArchivePath `
            -Path $entry.FullName `
            -Description 'ZIP 条目路径' `
            -AllowDirectory:$isDirectory
        if (-not $caseSensitivePaths.Add($canonical) -or
            -not $caseInsensitivePaths.Add($canonical)) {
            throw "ZIP 包含重复或仅大小写不同的条目：$canonical。"
        }
        $unixType = (($entry.ExternalAttributes -shr 16) -band 0xF000)
        if ($unixType -eq 0xA000 -or
            ($entry.ExternalAttributes -band [int][IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "ZIP 包含符号链接或重解析条目：$canonical。"
        }
        $entryRecords.Add([pscustomobject]@{
                Entry = $entry
                Path = $canonical
                IsDirectory = $isDirectory
            })
    }

    $manifestEntries = @($entryRecords | Where-Object {
            -not $_.IsDirectory -and $_.Path -ceq 'archive-manifest.json'
        })
    if ($manifestEntries.Count -ne 1) {
        throw "ZIP 必须包含唯一 archive-manifest.json，实际数量为 $($manifestEntries.Count)。"
    }
    $manifestStream = $manifestEntries[0].Entry.Open()
    try {
        $manifestMemory = [IO.MemoryStream]::new()
        try {
            $manifestStream.CopyTo($manifestMemory)
            $manifestBytes = $manifestMemory.ToArray()
        }
        finally {
            $manifestMemory.Dispose()
        }
    }
    finally {
        $manifestStream.Dispose()
    }
    $manifestSha256 = ([Convert]::ToHexString(
            [Security.Cryptography.SHA256]::HashData($manifestBytes))).ToLowerInvariant()
    $strictUtf8 = [Text.UTF8Encoding]::new($false, $true)
    $manifestText = $strictUtf8.GetString($manifestBytes).TrimStart([char]0xFEFF)
    try {
        $archiveManifest = $manifestText | ConvertFrom-Json -Depth 32
    }
    catch {
        throw "archive-manifest.json 不是有效 UTF-8 JSON：$($_.Exception.Message)"
    }

    if ([int](Get-RequiredProperty -Value $archiveManifest -Name 'schemaVersion' -Description '归档清单') -ne 2) {
        throw '归档清单 schemaVersion 必须为 2。'
    }
    Assert-TextIdentity -Value $archiveManifest -Name 'profileId' -Expected 'development-windows' -Description '归档清单'
    Assert-TextIdentity -Value $archiveManifest -Name 'target' -Expected 'Windows' -Description '归档清单'
    Assert-TextIdentity -Value $archiveManifest -Name 'packageVersion' -Expected $PackageVersion -Description '归档清单'
    Assert-TextIdentity -Value $archiveManifest -Name 'buildNumber' -Expected $BuildNumber -Description '归档清单'
    Assert-TextIdentity -Value $archiveManifest -Name 'sourceRevision' -Expected $SourceRevision -Description '归档清单'
    if ([int](Get-RequiredProperty `
            -Value $archiveManifest `
            -Name 'builtinCatalogCount' `
            -Description '归档清单') -ne 12) {
        throw '归档清单必须记录六包共十二份 Builtin Catalog。'
    }

    $fileRecords = @((Get-RequiredProperty `
                -Value $archiveManifest `
                -Name 'files' `
                -Description '归档清单'))
    if ($fileRecords.Count -eq 0) {
        throw '归档清单文件集合为空。'
    }
    $manifestPaths = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    $manifestPathsInsensitive = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    foreach ($record in $fileRecords) {
        $recordPath = Get-CanonicalArchivePath `
            -Path ([string](Get-RequiredProperty `
                    -Value $record `
                    -Name 'path' `
                    -Description '归档文件记录')) `
            -Description '归档文件记录路径'
        if ($recordPath -ceq 'archive-manifest.json' -or
            -not $manifestPaths.Add($recordPath) -or
            -not $manifestPathsInsensitive.Add($recordPath)) {
            throw "归档清单包含重复、大小写碰撞或自引用路径：$recordPath。"
        }
        $recordBytes = [int64](Get-RequiredProperty `
                -Value $record `
                -Name 'bytes' `
                -Description "归档文件记录 $recordPath")
        $recordHash = [string](Get-RequiredProperty `
                -Value $record `
                -Name 'sha256' `
                -Description "归档文件记录 $recordPath")
        if ($recordBytes -lt 0 -or $recordHash -cnotmatch '^[0-9a-f]{64}$') {
            throw "归档文件记录大小或 SHA-256 无效：$recordPath。"
        }
    }

    $zipFilePaths = @($entryRecords | Where-Object { -not $_.IsDirectory } |
        ForEach-Object { $_.Path })
    if ($zipFilePaths.Count -ne $fileRecords.Count + 1) {
        throw "ZIP 文件数量与归档清单不闭合：ZIP $($zipFilePaths.Count)，清单 $($fileRecords.Count)。"
    }
    foreach ($zipPath in $zipFilePaths) {
        if ($zipPath -cne 'archive-manifest.json' -and -not $manifestPaths.Contains($zipPath)) {
            throw "ZIP 包含归档清单外文件：$zipPath。"
        }
    }
    foreach ($manifestPath in $manifestPaths) {
        if ($zipFilePaths -cnotcontains $manifestPath) {
            throw "归档清单记录了 ZIP 中不存在的文件：$manifestPath。"
        }
    }

    $requiredPaths = @(
        'Player/TGFFramework.exe',
        'Player/TGFFramework_Data/StreamingAssets/tgf/BuildManifest.json',
        'Manifests/BootstrapPackage/BuildManifest.json',
        'Manifests/StreamingAssets/BuildManifest.json',
        'Reports/Build/development-windows.json',
        'Reports/Build/release-compatibility-development-windows.json',
        'Reports/Tests/editmode.xml',
        'Reports/Tests/playmode.xml',
        'Performance/Stage7/Editor/performance-evidence.json',
        'Performance/Stage7/Editor/benchmark-report.json',
        'Performance/Stage7/Windows/performance-evidence.json'
    )
    foreach ($requiredPath in $requiredPaths) {
        if (-not $manifestPaths.Contains($requiredPath)) {
            throw "Development Windows 归档缺少必需闭包文件：$requiredPath。"
        }
    }
    $packageNames = @(
        'BootstrapPackage',
        'CodePackage',
        'ConfigPackage',
        'LocalizationPackage',
        'ContentPackage',
        'PlatformPackage'
    )
    $manifestPathArray = @($manifestPaths)
    foreach ($packageName in $packageNames) {
        foreach ($catalogName in @('BuildinCatalog.json', 'BuildinCatalog.bytes')) {
            $catalogPath = "Resources/Builtin/$packageName/$catalogName"
            if (-not $manifestPaths.Contains($catalogPath)) {
                throw "Development Windows 归档缺少 Builtin Catalog：$catalogPath。"
            }
        }
        foreach ($builtinName in @(
                "${packageName}_${PackageVersion}.bytes",
                "${packageName}_${PackageVersion}.hash",
                "$packageName.version")) {
            $builtinPath = "Resources/Builtin/$packageName/$builtinName"
            if (-not $manifestPaths.Contains($builtinPath)) {
                throw "Development Windows 归档缺少 Builtin 必需文件：$builtinPath。"
            }
        }
        $sbpPrefix = "Resources/SBP/StandaloneWindows64/$packageName/$PackageVersion/"
        if (@($manifestPathArray | Where-Object {
                    $_.StartsWith($sbpPrefix, [StringComparison]::Ordinal)
                }).Count -eq 0) {
            throw "Development Windows 归档缺少六包 SBP 目录闭包：$sbpPrefix。"
        }
    }

    New-Item -ItemType Directory -Path $resolvedRollback -Force | Out-Null
    foreach ($entryRecord in $entryRecords) {
        $destination = [IO.Path]::GetFullPath(
            (Join-Path $resolvedRollback ($entryRecord.Path.Replace('/', '\'))))
        [void](Get-SafeRelativePath `
                -RootPath $resolvedRollback `
                -FullPath $destination `
                -Description 'ZIP 隔离解包目标')
        if ($entryRecord.IsDirectory) {
            New-Item -ItemType Directory -Path $destination -Force | Out-Null
            continue
        }
        $destinationDirectory = Split-Path -Parent $destination
        New-Item -ItemType Directory -Path $destinationDirectory -Force | Out-Null
        $sourceStream = $entryRecord.Entry.Open()
        try {
            $destinationStream = [IO.File]::Open(
                $destination,
                [IO.FileMode]::CreateNew,
                [IO.FileAccess]::Write,
                [IO.FileShare]::None)
            try {
                $sourceStream.CopyTo($destinationStream)
            }
            finally {
                $destinationStream.Dispose()
            }
        }
        finally {
            $sourceStream.Dispose()
        }
    }
}
finally {
    $archiveObject.Dispose()
}

Assert-ExtractedClosure `
    -RootPath $resolvedRollback `
    -FileRecords $fileRecords `
    -ManifestSha256 $manifestSha256

$buildReportPath = Join-Path $resolvedRollback 'Reports\Build\development-windows.json'
$buildReport = Read-JsonFile -Path $buildReportPath -Description 'Development Windows BuildReport'
if ([int](Get-RequiredProperty -Value $buildReport -Name 'schemaVersion' -Description 'BuildReport') -ne 2) {
    throw 'Development Windows BuildReport schemaVersion 必须为 2。'
}
Assert-TextIdentity -Value $buildReport -Name 'profileId' -Expected 'development-windows' -Description 'BuildReport'
Assert-TextIdentity -Value $buildReport -Name 'sourceRevision' -Expected $SourceRevision -Description 'BuildReport'
Assert-TextIdentity -Value $buildReport -Name 'buildNumber' -Expected $BuildNumber -Description 'BuildReport'
Assert-TextIdentity -Value $buildReport -Name 'result' -Expected 'Succeeded' -Description 'BuildReport'
Assert-TextIdentity -Value $buildReport -Name 'actualPlatform' -Expected 'StandaloneWindows64' -Description 'BuildReport'
Assert-TextIdentity -Value $buildReport -Name 'sdkSelectionId' -Expected 'sdk-none' -Description 'BuildReport'
foreach ($sdkReportHashField in @(
        'sdkGraphSha256',
        'sdkLockSha256',
        'sdkCatalogSha256',
        'packagesManifestSha256',
        'packagesLockSha256',
        'sdkAuditSha256')) {
    $sdkReportHash = [string](Get-RequiredProperty -Value $buildReport -Name $sdkReportHashField -Description 'BuildReport')
    if ($sdkReportHash -cnotmatch '^[0-9a-f]{64}$') {
        throw "BuildReport 的 $sdkReportHashField 不是小写 SHA-256。"
    }
}
if ([string](Get-RequiredProperty -Value $buildReport -Name 'sdkAuditPath' -Description 'BuildReport') -cnotmatch
    '^Artifacts/SdkAudit/development-windows/sdk-none/[0-9a-f]{64}/sdk-audit\.json$') {
    throw 'BuildReport 的 SDK audit 路径不符合隔离证据布局。'
}
if ((Get-RequiredProperty -Value $buildReport -Name 'platformMatches' -Description 'BuildReport') -isnot [bool] -or
    -not [bool](Get-RequiredProperty -Value $buildReport -Name 'platformMatches' -Description 'BuildReport') -or
    (Get-RequiredProperty -Value $buildReport -Name 'outputPathMatches' -Description 'BuildReport') -isnot [bool] -or
    -not [bool](Get-RequiredProperty -Value $buildReport -Name 'outputPathMatches' -Description 'BuildReport')) {
    throw 'Development Windows BuildReport 的平台或输出路径门禁未通过。'
}

$buildManifestRelativePaths = @(
    'Manifests\BootstrapPackage\BuildManifest.json',
    'Manifests\StreamingAssets\BuildManifest.json',
    'Player\TGFFramework_Data\StreamingAssets\tgf\BuildManifest.json'
)
$buildManifestHashes = [Collections.Generic.List[string]]::new()
foreach ($relativePath in $buildManifestRelativePaths) {
    $manifestPath = Join-Path $resolvedRollback $relativePath
    $manifestDocument = Read-JsonFile -Path $manifestPath -Description "BuildManifest $relativePath"
    if ([int](Get-RequiredProperty -Value $manifestDocument -Name 'schemaVersion' -Description 'BuildManifest') -ne 2) {
        throw "BuildManifest schemaVersion 必须为 2：$relativePath。"
    }
    Assert-TextIdentity -Value $manifestDocument -Name 'profileId' -Expected 'development-windows' -Description "BuildManifest $relativePath"
    Assert-TextIdentity -Value $manifestDocument -Name 'target' -Expected 'Windows64' -Description "BuildManifest $relativePath"
    Assert-TextIdentity -Value $manifestDocument -Name 'buildNumber' -Expected $BuildNumber -Description "BuildManifest $relativePath"
    Assert-TextIdentity -Value $manifestDocument -Name 'resourceVersion' -Expected $PackageVersion -Description "BuildManifest $relativePath"
    Assert-TextIdentity -Value $manifestDocument -Name 'codeVersion' -Expected $PackageVersion -Description "BuildManifest $relativePath"
    Assert-TextIdentity -Value $manifestDocument -Name 'sourceRevision' -Expected $SourceRevision -Description "BuildManifest $relativePath"
    Assert-TextIdentity -Value $manifestDocument -Name 'sdkSelectionId' -Expected 'sdk-none' -Description "BuildManifest $relativePath"
    foreach ($sdkHashField in @('sdkGraphSha256', 'packagesManifestSha256', 'packagesLockSha256')) {
        $sdkHash = [string](Get-RequiredProperty -Value $manifestDocument -Name $sdkHashField -Description "BuildManifest $relativePath")
        if ($sdkHash -cnotmatch '^[0-9a-f]{64}$') {
            throw "BuildManifest 的 $sdkHashField 不是小写 SHA-256：$relativePath。"
        }
    }
    if (@(Get-RequiredProperty -Value $manifestDocument -Name 'sdkCapabilityIds' -Description "BuildManifest $relativePath").Count -ne 0 -or
        @(Get-RequiredProperty -Value $manifestDocument -Name 'sdkProviderIds' -Description "BuildManifest $relativePath").Count -ne 0) {
        throw "sdk-none BuildManifest 不得声明 SDK 能力或提供方：$relativePath。"
    }
    $buildManifestHashes.Add(
        (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant())
}
if (@($buildManifestHashes | Select-Object -Unique).Count -ne 1) {
    throw '归档中的 Bootstrap、StreamingAssets 与 Player 内嵌 BuildManifest 字节不一致。'
}
$manifestInternalHash = [string](Get-RequiredProperty `
        -Value (Read-JsonFile `
            -Path (Join-Path $resolvedRollback $buildManifestRelativePaths[0]) `
            -Description 'BuildManifest') `
        -Name 'manifestSha256' `
        -Description 'BuildManifest')
if ($manifestInternalHash -cne [string](Get-RequiredProperty `
        -Value $buildReport `
        -Name 'manifestSha256' `
        -Description 'BuildReport')) {
    throw 'BuildReport 与归档 BuildManifest 的内部 SHA-256 身份不一致。'
}

$editorEvidence = Read-JsonFile `
    -Path (Join-Path $resolvedRollback 'Performance\Stage7\Editor\performance-evidence.json') `
    -Description 'Stage 7 Editor 性能证据'
Assert-TextIdentity -Value $editorEvidence -Name 'targetPlatform' -Expected 'Editor' -Description 'Stage 7 Editor 性能证据'
Assert-TextIdentity -Value (Get-RequiredProperty -Value $editorEvidence -Name 'benchmark' -Description 'Stage 7 Editor 性能证据') -Name 'sourceRevision' -Expected $SourceRevision -Description 'Stage 7 Editor 基准身份'
if ((Get-RequiredProperty -Value $editorEvidence -Name 'passed' -Description 'Stage 7 Editor 性能证据') -isnot [bool] -or
    -not [bool](Get-RequiredProperty -Value $editorEvidence -Name 'passed' -Description 'Stage 7 Editor 性能证据')) {
    throw 'Stage 7 Editor 性能证据未通过。'
}

$windowsEvidence = Read-JsonFile `
    -Path (Join-Path $resolvedRollback 'Performance\Stage7\Windows\performance-evidence.json') `
    -Description 'Stage 7 Windows 性能证据'
Assert-TextIdentity -Value $windowsEvidence -Name 'targetPlatform' -Expected 'Windows' -Description 'Stage 7 Windows 性能证据'
Assert-TextIdentity -Value (Get-RequiredProperty -Value $windowsEvidence -Name 'benchmark' -Description 'Stage 7 Windows 性能证据') -Name 'sourceRevision' -Expected $SourceRevision -Description 'Stage 7 Windows 基准身份'
$windowsMetrics = Get-RequiredProperty -Value $windowsEvidence -Name 'targetMetrics' -Description 'Stage 7 Windows 性能证据'
Assert-TextIdentity -Value $windowsMetrics -Name 'sourceRevision' -Expected $SourceRevision -Description 'Stage 7 Windows Player 指标'
Assert-TextIdentity -Value $windowsMetrics -Name 'buildNumber' -Expected $BuildNumber -Description 'Stage 7 Windows Player 指标'
Assert-TextIdentity -Value $windowsMetrics -Name 'buildProfile' -Expected 'development-windows' -Description 'Stage 7 Windows Player 指标'
if ((Get-RequiredProperty -Value $windowsEvidence -Name 'passed' -Description 'Stage 7 Windows 性能证据') -isnot [bool] -or
    -not [bool](Get-RequiredProperty -Value $windowsEvidence -Name 'passed' -Description 'Stage 7 Windows 性能证据')) {
    throw 'Stage 7 Windows 性能证据未通过。'
}

$trackedStatus = @(Get-FrameworkGitStatus `
        -ProjectRoot $resolvedProject `
        -UntrackedFiles no `
        -ExcludedRelativePaths $frozenGitStatusExcludedRelativePaths)
if ($trackedStatus.Count -ne 0) {
    throw (
        '隔离回滚冒烟前工作区存在跟踪文件变更，无法证明验证器与冒烟入口受提交身份约束：' +
        ($trackedStatus -join '；'))
}

$rollbackPlayerPath = Join-Path $resolvedRollback 'Player\TGFFramework.exe'
$rollbackPlayerSha256 = (Get-FileHash `
        -LiteralPath $rollbackPlayerPath `
        -Algorithm SHA256).Hash.ToLowerInvariant()
$smokeScript = Join-Path $resolvedProject 'Tools\Build\Invoke-WindowsPlayerSmoke.ps1'
if (-not (Test-Path -LiteralPath $smokeScript -PathType Leaf)) {
    throw "隔离回滚缺少 Windows Player 冒烟入口：$smokeScript。"
}
$runtimeOverrideNames = @(
    'TGF_RESOURCE_PRIMARY_URL',
    'TGF_RESOURCE_FALLBACK_URL',
    'TGF_SERVER_ENDPOINT'
)
$runtimeOverrideSnapshot = @{}
foreach ($name in $runtimeOverrideNames) {
    $runtimeOverrideSnapshot[$name] = [Environment]::GetEnvironmentVariable(
        $name,
        [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable(
        $name,
        $null,
        [EnvironmentVariableTarget]::Process)
}
$locationPushed = $false
try {
    New-Item -ItemType Directory -Path $resolvedSmokeRoot -Force | Out-Null
    Push-Location $resolvedSmokeRoot
    $locationPushed = $true
    $smokeOutput = @(& pwsh -NoProfile `
            -File $smokeScript `
            -PlayerPath $rollbackPlayerPath `
            -ProjectPath $resolvedSmokeRoot `
            -TimeoutSeconds 120 `
            -RequireDotweenAot 2>&1 |
        Tee-Object -FilePath $smokeTranscriptPath |
        ForEach-Object { $_.ToString() })
    $smokeExitCode = $LASTEXITCODE
}
finally {
    if ($locationPushed) {
        Pop-Location
    }
    foreach ($name in $runtimeOverrideNames) {
        [Environment]::SetEnvironmentVariable(
            $name,
            $runtimeOverrideSnapshot[$name],
            [EnvironmentVariableTarget]::Process)
    }
}
$smokeReadyMarker = '[FRAMEWORK_WINDOWS_PLAYER_SMOKE_READY]'
if ($smokeExitCode -ne 0 -or
    $smokeOutput.Count -ne 1 -or
    $smokeOutput[0] -cne $smokeReadyMarker) {
    throw "隔离解包 Player 冒烟失败或未返回唯一严格成功标记；退出码 $smokeExitCode，输出数 $($smokeOutput.Count)。"
}
$smokeMarkerCount = 1
$smokePlayerLogs = @(Get-ChildItem `
        -LiteralPath (Join-Path $resolvedSmokeRoot 'Logs\PlayerSmoke') `
        -File `
        -Filter 'windows-player-*.log')
if ($smokePlayerLogs.Count -ne 1) {
    throw "隔离回滚冒烟必须生成唯一 Player 日志，实际数量为 $($smokePlayerLogs.Count)。"
}
$smokePlayerLog = $smokePlayerLogs[0]
$smokePlayerLogSha256 = (Get-FileHash `
        -LiteralPath $smokePlayerLog.FullName `
        -Algorithm SHA256).Hash.ToLowerInvariant()
$remainingRollbackPlayers = @(Get-CimInstance Win32_Process | Where-Object {
        $_.ExecutablePath -and
        [string]::Equals(
            [IO.Path]::GetFullPath($_.ExecutablePath),
            [IO.Path]::GetFullPath($rollbackPlayerPath),
            [StringComparison]::OrdinalIgnoreCase)
    })
if ($remainingRollbackPlayers.Count -ne 0) {
    throw "隔离回滚冒烟后仍存在当前解包 Player 进程：$($remainingRollbackPlayers.ProcessId -join ',')。"
}

Assert-ExtractedClosure `
    -RootPath $resolvedRollback `
    -FileRecords $fileRecords `
    -ManifestSha256 $manifestSha256
$archiveSha256After = (Get-FileHash `
        -LiteralPath $resolvedArchive `
        -Algorithm SHA256).Hash.ToLowerInvariant()
if ($archiveSha256After -cne $archiveSha256Before) {
    throw '隔离回滚验证后正式 ZIP 摘要发生变化。'
}

$smokeTranscriptSha256 = (Get-FileHash `
        -LiteralPath $smokeTranscriptPath `
        -Algorithm SHA256).Hash.ToLowerInvariant()
$report = [ordered]@{
    schemaVersion = 1
    generatedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    passed = $true
    profileId = 'development-windows'
    target = 'Windows'
    packageVersion = $PackageVersion
    buildNumber = $BuildNumber
    sourceRevision = $SourceRevision
    archive = [ordered]@{
        path = Get-SafeRelativePath -RootPath $resolvedProject -FullPath $resolvedArchive -Description '正式归档报告路径'
        bytes = $archiveItem.Length
        sha256BeforeRollback = $archiveSha256Before
        sha256AfterRollback = $archiveSha256After
        manifestSha256 = $manifestSha256
        manifestFileCount = $fileRecords.Count
        builtinCatalogCount = 12
    }
    rollback = [ordered]@{
        directory = Get-SafeRelativePath -RootPath $resolvedProject -FullPath $resolvedRollback -Description '隔离回滚报告路径'
        playerPath = Get-SafeRelativePath -RootPath $resolvedProject -FullPath $rollbackPlayerPath -Description '隔离回滚 Player 路径'
        playerSha256 = $rollbackPlayerSha256
        smokeInvocationLog = Get-SafeRelativePath -RootPath $resolvedProject -FullPath $smokeTranscriptPath -Description '回滚冒烟日志路径'
        smokeInvocationLogSha256 = $smokeTranscriptSha256
        smokeProjectPath = Get-SafeRelativePath -RootPath $resolvedProject -FullPath $resolvedSmokeRoot -Description '回滚冒烟隔离根目录'
        playerLog = Get-SafeRelativePath -RootPath $resolvedProject -FullPath $smokePlayerLog.FullName -Description '回滚 Player 日志路径'
        playerLogSha256 = $smokePlayerLogSha256
        smokeReadyMarkerCount = $smokeMarkerCount
        manifestClosureBeforeSmoke = $true
        manifestClosureAfterSmoke = $true
    }
}
$report | ConvertTo-Json -Depth 12 | Set-Content `
    -LiteralPath $resolvedReport `
    -Encoding utf8NoBOM
$reportSha256 = (Get-FileHash `
        -LiteralPath $resolvedReport `
        -Algorithm SHA256).Hash.ToLowerInvariant()
Write-Output "[FRAMEWORK_DEVELOPMENT_ARCHIVE_ROLLBACK_READY] report=$resolvedReport sha256=$reportSha256 archiveSha256=$archiveSha256After"

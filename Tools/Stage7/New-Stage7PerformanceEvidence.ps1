[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [string]$BenchmarkReportPath = 'Logs\Stage7\benchmark-report.json',

    [ValidateSet('Editor', 'Windows', 'Android', 'iOS', 'WebGL')]
    [string]$TargetPlatform = 'Editor',

    [string]$MetricsPath = '',

    [string]$ProfilerDataPath = '',

    [string]$ProfileAnalyzerDataPath = '',

    [string[]]$MemorySnapshotPaths = @(),

    [ValidateRange(0.001, 600000.0)]
    [double]$MaxJobsMedianMilliseconds = 250.0,

    [ValidateRange(0.001, 1000.0)]
    [double]$MaxJobsToManagedRatio = 12.0,

    [ValidateRange(1, 1000000)]
    [int]$MinimumSampleFrameCount = 300,

    [double]$MaxMainThreadMedianMilliseconds,

    [double]$MaxRenderThreadMedianMilliseconds,

    [double]$MaxWorkerMedianMilliseconds,

    [double]$MaxGcAllocBytesPerFrame,

    [double]$MaxNativePeakBytes,

    [double]$MaxNativeAfterShutdownBytes,

    [string]$OutputPath = ''
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

. (Join-Path $PSScriptRoot 'Stage7Json.ps1')
$scriptBoundParameters = @{}
foreach ($parameterEntry in $PSBoundParameters.GetEnumerator()) {
    $scriptBoundParameters[$parameterEntry.Key] = $parameterEntry.Value
}

function Resolve-ExistingFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    if ([string]::IsNullOrWhiteSpace($Path)) {
        throw "$Description 路径不能为空。"
    }

    $candidate = if ([System.IO.Path]::IsPathRooted($Path)) {
        $Path
    }
    else {
        Join-Path $resolvedProject $Path
    }

    if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
        throw "$Description 不存在：$candidate。"
    }

    return (Resolve-Path -LiteralPath $candidate).Path
}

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
    if ($null -eq $property -or $null -eq $property.Value) {
        throw "$Description 缺少必填字段：$Name。"
    }

    return $property.Value
}

function ConvertTo-FiniteDouble {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$Description,

        [switch]$AllowZero
    )

    try {
        $number = [Convert]::ToDouble($Value, [Globalization.CultureInfo]::InvariantCulture)
    }
    catch {
        throw "$Description 必须是数值。"
    }

    if ([double]::IsNaN($number) -or [double]::IsInfinity($number)) {
        throw "$Description 必须是有限数值。"
    }

    if (($AllowZero -and $number -lt 0.0) -or (-not $AllowZero -and $number -le 0.0)) {
        $condition = if ($AllowZero) { '大于或等于零' } else { '大于零' }
        throw "$Description 必须$condition。"
    }

    return $number
}

function Get-Median {
    param([Parameter(Mandatory = $true)][double[]]$Values)

    if ($Values.Count -eq 0) {
        throw '无法计算空采样集合的中位数。'
    }

    $ordered = [double[]]$Values.Clone()
    [Array]::Sort($ordered)
    return $ordered[[int][Math]::Floor($ordered.Count / 2)]
}

function Assert-NearlyEqual {
    param(
        [Parameter(Mandatory = $true)][double]$Actual,
        [Parameter(Mandatory = $true)][double]$Expected,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $tolerance = [Math]::Max(0.0005, [Math]::Abs($Expected) * 0.000001)
    if ([Math]::Abs($Actual - $Expected) -gt $tolerance) {
        throw "$Description 与原始采样不一致：报告值 $Actual，重算值 $Expected。"
    }
}

function Assert-NonPlaceholderText {
    param(
        [Parameter(Mandatory = $true)][object]$Value,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $text = [Convert]::ToString($Value, [Globalization.CultureInfo]::InvariantCulture)
    if ([string]::IsNullOrWhiteSpace($text) -or
        $text -match '^(?i:\s*(待采样|待填写|TODO|FIXME|placeholder|unknown|n/?a|未提供)\s*)$') {
        throw "$Description 不能是空值或占位内容。"
    }

    return $text.Trim()
}

function Get-RepositoryRelativePath {
    param([Parameter(Mandatory = $true)][string]$Path)

    $rootPrefix = $resolvedProject.TrimEnd([char[]]@('\', '/')) +
        [System.IO.Path]::DirectorySeparatorChar
    if ($Path.StartsWith($rootPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        return $Path.Substring($rootPrefix.Length).Replace('\', '/')
    }

    return $Path.Replace('\', '/')
}

function Get-ArtifactDescriptor {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Kind,
        [Parameter(Mandatory = $true)][string[]]$AllowedExtensions,
        [long]$MinimumSizeBytes = 1024
    )

    $extension = [System.IO.Path]::GetExtension($Path)
    if ($AllowedExtensions -notcontains $extension.ToLowerInvariant()) {
        throw "$Kind 文件扩展名无效：$extension。"
    }

    $item = Get-Item -LiteralPath $Path
    if ($item.Length -lt $MinimumSizeBytes) {
        throw "$Kind 文件小于 $MinimumSizeBytes 字节，拒绝把空文件或占位文件作为采样证据：$Path。"
    }

    return [ordered]@{
        kind = $Kind
        path = Get-RepositoryRelativePath -Path $Path
        sizeBytes = $item.Length
        sha256 = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
        lastWriteUtc = $item.LastWriteTimeUtc.ToString('O')
    }
}

function Assert-BinaryEvidenceFile {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Description
    )

    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $bufferSize = [int][Math]::Min(4096L, $stream.Length)
        $buffer = [byte[]]::new($bufferSize)
        $read = $stream.Read($buffer, 0, $buffer.Length)
        $hasBinaryByte = $false
        for ($index = 0; $index -lt $read; $index++) {
            $value = $buffer[$index]
            if ($value -eq 0 -or $value -lt 9 -or ($value -gt 13 -and $value -lt 32)) {
                $hasBinaryByte = $true
                break
            }
        }
        if (-not $hasBinaryByte) {
            throw "$Description 内容看起来是纯文本，拒绝作为 Unity 二进制采样证据：$Path。"
        }
    }
    finally {
        $stream.Dispose()
    }
}

function Assert-MemorySnapshotFormat {
    param([Parameter(Mandatory = $true)][string]$Path)

    $expectedHead = [uint32]::Parse(
        'AEABCDCD',
        [Globalization.NumberStyles]::HexNumber,
        [Globalization.CultureInfo]::InvariantCulture)
    $expectedTail = [uint32]::Parse(
        'ABCDCDAE',
        [Globalization.NumberStyles]::HexNumber,
        [Globalization.CultureInfo]::InvariantCulture)
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        if ($stream.Length -lt 12) {
            throw "Memory Profiler 快照过短：$Path。"
        }
        $reader = [System.IO.BinaryReader]::new($stream)
        $head = $reader.ReadUInt32()
        $stream.Seek(-4, [System.IO.SeekOrigin]::End) | Out-Null
        $tail = $reader.ReadUInt32()
        if ($head -ne $expectedHead -or $tail -ne $expectedTail) {
            throw "Memory Profiler 快照头尾签名无效：$Path。"
        }
    }
    finally {
        $stream.Dispose()
    }
}

function Assert-BudgetParameter {
    param([Parameter(Mandatory = $true)][string]$Name)

    if (-not $scriptBoundParameters.ContainsKey($Name)) {
        throw "目标平台证据必须显式配置预算参数：-$Name。"
    }

    $value = [double]$scriptBoundParameters[$Name]
    $zeroAllowedBudgets = @(
        'MaxGcAllocBytesPerFrame',
        'MaxNativePeakBytes',
        'MaxNativeAfterShutdownBytes'
    )
    $invalidRange = if ($zeroAllowedBudgets -contains $Name) {
        $value -lt 0.0
    }
    else {
        $value -le 0.0
    }
    if ([double]::IsNaN($value) -or [double]::IsInfinity($value) -or $invalidRange) {
        $condition = if ($zeroAllowedBudgets -contains $Name) {
            '大于或等于零'
        }
        else {
            '大于零'
        }
        throw "预算参数 -$Name 必须是$condition的有限数值。"
    }
}

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$projectVersionPath = Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt'
if (-not (Test-Path -LiteralPath $projectVersionPath -PathType Leaf)) {
    throw "项目路径无效，缺少 ProjectVersion.txt：$resolvedProject。"
}

$versionMatch = Select-String -LiteralPath $projectVersionPath -Pattern '^m_EditorVersion:\s*(\S+)\s*$'
if ($null -eq $versionMatch) {
    throw '无法从 ProjectVersion.txt 读取 Unity 版本。'
}
$projectUnityVersion = $versionMatch.Matches[0].Groups[1].Value

$headRevision = (& git -C $resolvedProject rev-parse --verify HEAD | Out-String).Trim().ToLowerInvariant()
if ($LASTEXITCODE -ne 0 -or $headRevision -cnotmatch '^[0-9a-f]{40}$') {
    throw '无法取得当前四十位 Git HEAD 修订号，拒绝生成无法追溯的阶段7证据。'
}

$benchmarkPath = Resolve-ExistingFile -Path $BenchmarkReportPath -Description '阶段7基准报告'
$benchmark = Get-Content -LiteralPath $benchmarkPath -Raw -Encoding UTF8 | ConvertFrom-Json

if ((Get-RequiredProperty -Value $benchmark -Name 'schemaVersion' -Description '阶段7基准报告') -ne '2') {
    throw '阶段7基准报告 schemaVersion 必须为 2。'
}
if ((Get-RequiredProperty -Value $benchmark -Name 'unityVersion' -Description '阶段7基准报告') -ne $projectUnityVersion) {
    throw "阶段7基准报告 Unity 版本与项目不一致，要求 $projectUnityVersion。"
}
$benchmarkSourceRevision = [string](Get-RequiredProperty `
    -Value $benchmark `
    -Name 'sourceRevision' `
    -Description '阶段7基准报告')
if ($benchmarkSourceRevision -cne $headRevision) {
    throw "阶段7基准报告 sourceRevision 必须与当前 HEAD 完全一致：$headRevision。"
}
if ((Get-RequiredProperty -Value $benchmark -Name 'burstVersion' -Description '阶段7基准报告') -ne '1.8.30') {
    throw '阶段7基准报告 Burst 版本必须为 1.8.30。'
}
if ((Get-RequiredProperty -Value $benchmark -Name 'collectionsVersion' -Description '阶段7基准报告') -ne '6.5.0') {
    throw '阶段7基准报告 Collections 版本必须为 6.5.0。'
}
if (-not [bool](Get-RequiredProperty -Value $benchmark -Name 'burstEnabled' -Description '阶段7基准报告')) {
    throw '阶段7基准必须在 Burst 启用状态运行。'
}
if ([bool](Get-RequiredProperty -Value $benchmark -Name 'entitiesEnabled' -Description '阶段7基准报告')) {
    throw '阶段7基准不得启用 Entities。'
}
if ([int](Get-RequiredProperty -Value $benchmark -Name 'workloadSeed' -Description '阶段7基准报告') -ne 20260827) {
    throw '阶段7基准固定种子必须为 20260827。'
}

$entityCount = [int](Get-RequiredProperty -Value $benchmark -Name 'entityCount' -Description '阶段7基准报告')
$warmupCount = [int](Get-RequiredProperty -Value $benchmark -Name 'warmupCount' -Description '阶段7基准报告')
$measurementCount = [int](Get-RequiredProperty -Value $benchmark -Name 'measurementCount' -Description '阶段7基准报告')
if ($entityCount -lt 10000 -or $warmupCount -lt 2 -or $measurementCount -lt 7 -or ($measurementCount % 2) -eq 0) {
    throw '阶段7基准必须包含至少 10000 对象、2 次预热和不少于 7 次奇数轮采样。'
}

$jobsRaw = @(Get-RequiredProperty -Value $benchmark -Name 'jobsSamplesMilliseconds' -Description '阶段7基准报告')
$managedRaw = @(Get-RequiredProperty -Value $benchmark -Name 'managedSamplesMilliseconds' -Description '阶段7基准报告')
if ($jobsRaw.Count -ne $measurementCount -or $managedRaw.Count -ne $measurementCount) {
    throw '阶段7基准采样数组长度与 measurementCount 不一致。'
}

$jobsSamples = @($jobsRaw | ForEach-Object {
    ConvertTo-FiniteDouble -Value $_ -Description 'Jobs 采样耗时'
})
$managedSamples = @($managedRaw | ForEach-Object {
    ConvertTo-FiniteDouble -Value $_ -Description '托管参考采样耗时'
})
$jobsMedian = Get-Median -Values $jobsSamples
$managedMedian = Get-Median -Values $managedSamples
if ($managedMedian -le 0.0) {
    throw '托管参考中位数必须大于零，无法接受零耗时占位数据。'
}

$reportedJobsMedian = ConvertTo-FiniteDouble `
    -Value (Get-RequiredProperty -Value $benchmark -Name 'jobsMedianMilliseconds' -Description '阶段7基准报告') `
    -Description 'Jobs 中位数'
$reportedManagedMedian = ConvertTo-FiniteDouble `
    -Value (Get-RequiredProperty -Value $benchmark -Name 'managedMedianMilliseconds' -Description '阶段7基准报告') `
    -Description '托管参考中位数'
Assert-NearlyEqual -Actual $reportedJobsMedian -Expected $jobsMedian -Description 'Jobs 中位数'
Assert-NearlyEqual -Actual $reportedManagedMedian -Expected $managedMedian -Description '托管参考中位数'

$snapshotSha256 = [string](Get-RequiredProperty -Value $benchmark -Name 'snapshotSha256' -Description '阶段7基准报告')
if ($snapshotSha256 -cnotmatch '^[0-9a-f]{64}$') {
    throw '阶段7基准 snapshotSha256 必须是 64 位小写十六进制。'
}
if (-not [bool](Get-RequiredProperty -Value $benchmark -Name 'passed' -Description '阶段7基准报告')) {
    throw '阶段7基准内部退化门禁未通过。'
}

$jobsToManagedRatio = $jobsMedian / $managedMedian
$budgetChecks = [ordered]@{
    jobsMedianMilliseconds = [ordered]@{
        actual = $jobsMedian
        maximum = $MaxJobsMedianMilliseconds
        passed = $jobsMedian -le $MaxJobsMedianMilliseconds
    }
    jobsToManagedRatio = [ordered]@{
        actual = $jobsToManagedRatio
        maximum = $MaxJobsToManagedRatio
        passed = $jobsToManagedRatio -le $MaxJobsToManagedRatio
    }
}

$targetMetrics = $null
$cooldownEvidence = $null
$snapshotFinalizationEvidence = $null
$artifacts = @()
if ($TargetPlatform -ne 'Editor') {
    $requiredBudgets = @(
        'MaxMainThreadMedianMilliseconds',
        'MaxRenderThreadMedianMilliseconds',
        'MaxWorkerMedianMilliseconds',
        'MaxGcAllocBytesPerFrame',
        'MaxNativePeakBytes',
        'MaxNativeAfterShutdownBytes'
    )
    foreach ($budgetName in $requiredBudgets) {
        Assert-BudgetParameter -Name $budgetName
    }

    $metricsFile = Resolve-ExistingFile -Path $MetricsPath -Description '目标平台指标 JSON'
    $profilerFile = Resolve-ExistingFile -Path $ProfilerDataPath -Description 'Unity Profiler 原始数据'
    $analyzerFile = Resolve-ExistingFile -Path $ProfileAnalyzerDataPath -Description 'Profile Analyzer 数据'
    if ($TargetPlatform -eq 'Windows' -and $MemorySnapshotPaths.Count -ne 3) {
        throw 'Windows 目标平台证据必须恰好提供稳态、峰值与 Shutdown 后三份 Memory Profiler .snap 快照。'
    }
    if ($TargetPlatform -ne 'Windows' -and $MemorySnapshotPaths.Count -lt 2) {
        throw '目标平台证据必须提供至少两个 Memory Profiler .snap 快照。'
    }
    $snapshotFiles = @($MemorySnapshotPaths | ForEach-Object {
        Resolve-ExistingFile -Path $_ -Description 'Memory Profiler 快照'
    })
    if ($TargetPlatform -eq 'Windows') {
        $windowsCaptureDirectory = Split-Path -Parent $metricsFile
        if ([IO.Path]::GetFileName($metricsFile) -cne 'target-metrics.json' -or
            -not [string]::Equals(
                [IO.Path]::GetFullPath($profilerFile),
                [IO.Path]::GetFullPath((Join-Path $windowsCaptureDirectory 'stage7-player.raw')),
                [StringComparison]::OrdinalIgnoreCase) -or
            -not [string]::Equals(
                [IO.Path]::GetFullPath($analyzerFile),
                [IO.Path]::GetFullPath((Join-Path $windowsCaptureDirectory 'stage7-player.pdata')),
                [StringComparison]::OrdinalIgnoreCase)) {
            throw 'Windows 目标平台指标、Profiler 原始数据与 Profile Analyzer 数据必须来自同一固定采集目录。'
        }

        $expectedWindowsSnapshotNames = @(
            'memory-steady.snap',
            'memory-peak.snap',
            'memory-after-shutdown.snap'
        )
        $uniqueWindowsSnapshotPaths =
            [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        $uniqueWindowsSnapshotHashes =
            [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
        for ($snapshotIndex = 0; $snapshotIndex -lt $snapshotFiles.Count; $snapshotIndex++) {
            $snapshotFile = $snapshotFiles[$snapshotIndex]
            if (-not $uniqueWindowsSnapshotPaths.Add([IO.Path]::GetFullPath($snapshotFile))) {
                throw 'Windows 目标平台证据不得重复使用同一份 Memory Profiler 快照。'
            }
            if ([IO.Path]::GetFileName($snapshotFile) -cne $expectedWindowsSnapshotNames[$snapshotIndex]) {
                throw "Windows 目标平台快照顺序或名称错误：第 $($snapshotIndex + 1) 份必须为 $($expectedWindowsSnapshotNames[$snapshotIndex])。"
            }
            $expectedSnapshotPath = Join-Path `
                $windowsCaptureDirectory `
                $expectedWindowsSnapshotNames[$snapshotIndex]
            if (-not [string]::Equals(
                    [IO.Path]::GetFullPath($snapshotFile),
                    [IO.Path]::GetFullPath($expectedSnapshotPath),
                    [StringComparison]::OrdinalIgnoreCase)) {
                throw 'Windows 三份 Memory Profiler 快照必须与目标指标位于同一本轮采集目录。'
            }
            $snapshotHash = (Get-FileHash -LiteralPath $snapshotFile -Algorithm SHA256).Hash
            if (-not $uniqueWindowsSnapshotHashes.Add($snapshotHash)) {
                throw 'Windows 三份 Memory Profiler 快照的内容不得重复。'
            }
        }

        $captureMetadataFile = Resolve-ExistingFile `
            -Path (Join-Path $windowsCaptureDirectory 'capture-metadata.json') `
            -Description 'Windows Player 采集元数据'
        $snapshotProgressFile = Resolve-ExistingFile `
            -Path (Join-Path $windowsCaptureDirectory 'snapshot-progress.json') `
            -Description 'Windows Player 快照进度'
        if ((Test-Path `
                -LiteralPath (Join-Path $windowsCaptureDirectory 'snapshot-timeout.json') `
                -PathType Leaf) -or
            @(Get-ChildItem -LiteralPath $windowsCaptureDirectory -Filter '*.tmpsnap' -File).Count -gt 0) {
            throw 'Windows 采集目录包含快照超时或未完成的临时快照，拒绝生成成功证据。'
        }

        $captureMetadataJson = Get-Content -LiteralPath $captureMetadataFile -Raw -Encoding UTF8
        $captureMetadata = ConvertFrom-Stage7Json -Json $captureMetadataJson
        $snapshotProgressJson = Get-Content -LiteralPath $snapshotProgressFile -Raw -Encoding UTF8
        $snapshotProgress = ConvertFrom-Stage7Json -Json $snapshotProgressJson
        $captureId = [string](Get-RequiredProperty `
            -Value $captureMetadata `
            -Name 'captureId' `
            -Description 'Windows Player 采集元数据')
        $recordedRawProfilerBytes = [long](Get-RequiredProperty `
            -Value $captureMetadata `
            -Name 'rawProfilerBytes' `
            -Description 'Windows Player 采集元数据')
        $recordedRawProfilerSha256 = [string](Get-RequiredProperty `
            -Value $captureMetadata `
            -Name 'rawProfilerSha256' `
            -Description 'Windows Player 采集元数据')
        $actualRawProfilerItem = Get-Item -LiteralPath $profilerFile
        $actualRawProfilerSha256 =
            (Get-FileHash -LiteralPath $profilerFile -Algorithm SHA256).Hash.ToLowerInvariant()
        if ([string]$captureMetadata.schemaVersion -cne '4' -or
            [string]$captureMetadata.captureMode -cne 'production' -or
            [int]$captureMetadata.shutdownInvocationCount -ne 1 -or
            [int]$captureMetadata.persistentContainersBeforeShutdown -ne 3 -or
            [int]$captureMetadata.persistentContainersAfterShutdown -ne 0 -or
            [string]::IsNullOrWhiteSpace([string]$captureMetadata.serviceDisposeCompletedUtc) -or
            [string]::IsNullOrWhiteSpace($captureId) -or
            $recordedRawProfilerBytes -le 0 -or
            $actualRawProfilerItem.Length -ne $recordedRawProfilerBytes -or
            $recordedRawProfilerSha256 -cnotmatch '^[0-9a-f]{64}$' -or
            $actualRawProfilerSha256 -cne $recordedRawProfilerSha256 -or
            -not [string]::IsNullOrWhiteSpace([string]$captureMetadata.failure) -or
            [string]$snapshotProgress.schemaVersion -cne '4' -or
            [string]$snapshotProgress.captureId -cne $captureId -or
            [string]$snapshotProgress.captureMode -cne 'production' -or
            [int]$snapshotProgress.shutdownInvocationCount -ne 1 -or
            [int]$snapshotProgress.persistentContainersBeforeShutdown -ne 3 -or
            [int]$snapshotProgress.persistentContainersAfterShutdown -ne 0 -or
            [string]$snapshotProgress.serviceDisposeCompletedUtc -cne
                [string]$captureMetadata.serviceDisposeCompletedUtc -or
            [int]$snapshotProgress.sequence -ne 3 -or
            [string]$snapshotProgress.snapshot -cne 'memory-after-shutdown.snap' -or
            [string]$snapshotProgress.state -cne 'completed' -or
            [string]::IsNullOrWhiteSpace([string]$snapshotProgress.startedUtc) -or
            [string]::IsNullOrWhiteSpace([string]$snapshotProgress.completedUtc)) {
            throw 'Windows Player 采集元数据与最终三快照进度没有形成同一轮成功闭包。'
        }
        $snapshotFinalizationEvidence = Assert-Stage7SnapshotFinalizationEvidence `
            -Metadata $captureMetadata `
            -Progress $snapshotProgress `
            -CaptureMode 'production'
        $cooldownEvidence = Assert-Stage7CaptureCooldownEvidence `
            -Metadata $captureMetadata `
            -Progress $snapshotProgress
        $snapshotStartedUtc = ConvertTo-Stage7DateTimeOffset `
            -Value $snapshotProgress.startedUtc `
            -Description 'Windows Player 最终快照开始时间'
        $snapshotCompletedUtc = ConvertTo-Stage7DateTimeOffset `
            -Value $snapshotProgress.completedUtc `
            -Description 'Windows Player 最终快照完成时间'
        if ($snapshotCompletedUtc -le $snapshotStartedUtc) {
            throw 'Windows Player 最终快照进度时间范围无效。'
        }

        $capturePathFields = [ordered]@{
            rawProfilerPath = 'stage7-player.raw'
            steadySnapshotPath = 'memory-steady.snap'
            peakSnapshotPath = 'memory-peak.snap'
            afterShutdownSnapshotPath = 'memory-after-shutdown.snap'
        }
        foreach ($capturePathEntry in $capturePathFields.GetEnumerator()) {
            $recordedPath = [string](Get-RequiredProperty `
                -Value $captureMetadata `
                -Name $capturePathEntry.Key `
                -Description 'Windows Player 采集元数据')
            $expectedRecordedPath = Join-Path $windowsCaptureDirectory $capturePathEntry.Value
            if (-not [string]::Equals(
                    [IO.Path]::GetFullPath($recordedPath),
                    [IO.Path]::GetFullPath($expectedRecordedPath),
                    [StringComparison]::OrdinalIgnoreCase)) {
                throw "Windows Player 采集元数据路径不是本轮固定文件：$($capturePathEntry.Key)。"
            }
        }
    }

    $metrics = Get-Content -LiteralPath $metricsFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if ((Get-RequiredProperty -Value $metrics -Name 'schemaVersion' -Description '目标平台指标') -ne '1') {
        throw '目标平台指标 schemaVersion 必须为 1。'
    }
    if ((Get-RequiredProperty -Value $metrics -Name 'platform' -Description '目标平台指标') -cne $TargetPlatform) {
        throw "目标平台指标 platform 必须严格等于 $TargetPlatform。"
    }
    if ((Get-RequiredProperty -Value $metrics -Name 'unityVersion' -Description '目标平台指标') -cne $projectUnityVersion) {
        throw "目标平台指标 Unity 版本与项目不一致，要求 $projectUnityVersion。"
    }
    if (-not [bool](Get-RequiredProperty -Value $metrics -Name 'developmentBuild' -Description '目标平台指标') -or
        -not [bool](Get-RequiredProperty -Value $metrics -Name 'autoconnectProfiler' -Description '目标平台指标')) {
        throw '目标平台采样必须来自启用 Autoconnect Profiler 的 Development Build。'
    }

    $deviceModel = Assert-NonPlaceholderText `
        -Value (Get-RequiredProperty -Value $metrics -Name 'deviceModel' -Description '目标平台指标') `
        -Description '设备型号'
    $operatingSystem = Assert-NonPlaceholderText `
        -Value (Get-RequiredProperty -Value $metrics -Name 'operatingSystem' -Description '目标平台指标') `
        -Description '操作系统'
    $buildProfile = Assert-NonPlaceholderText `
        -Value (Get-RequiredProperty -Value $metrics -Name 'buildProfile' -Description '目标平台指标') `
        -Description '构建配置'
    $buildNumber = Assert-NonPlaceholderText `
        -Value (Get-RequiredProperty -Value $metrics -Name 'buildNumber' -Description '目标平台指标') `
        -Description '构建编号'
    $sourceRevision = Assert-NonPlaceholderText `
        -Value (Get-RequiredProperty -Value $metrics -Name 'sourceRevision' -Description '目标平台指标') `
        -Description '源码修订号'
    if ($sourceRevision -cnotmatch '^[0-9a-f]{40,64}$') {
        throw '目标平台指标 sourceRevision 必须是 40 到 64 位小写十六进制修订号。'
    }
    if ($sourceRevision -cne $benchmarkSourceRevision) {
        throw '目标平台指标与编辑器基准必须来自同一源码修订号。'
    }

    $sampleFrameCount = [int](Get-RequiredProperty -Value $metrics -Name 'sampleFrameCount' -Description '目标平台指标')
    if ($sampleFrameCount -lt $MinimumSampleFrameCount) {
        throw "目标平台指标至少需要 $MinimumSampleFrameCount 帧，实际为 $sampleFrameCount。"
    }

    $startedText = [string](Get-RequiredProperty -Value $metrics -Name 'captureStartedUtc' -Description '目标平台指标')
    $endedText = [string](Get-RequiredProperty -Value $metrics -Name 'captureEndedUtc' -Description '目标平台指标')
    $started = [DateTimeOffset]::MinValue
    $ended = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse(
            $startedText,
            [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::AssumeUniversal,
            [ref]$started) -or
        -not [DateTimeOffset]::TryParse(
            $endedText,
            [Globalization.CultureInfo]::InvariantCulture,
            [Globalization.DateTimeStyles]::AssumeUniversal,
            [ref]$ended) -or
        $ended -le $started) {
        throw '目标平台指标必须包含有效且递增的 captureStartedUtc/captureEndedUtc。'
    }

    $metricNames = @(
        'mainThreadMedianMilliseconds',
        'renderThreadMedianMilliseconds',
        'workerMedianMilliseconds',
        'gcAllocBytesPerFrame',
        'nativePeakBytes',
        'nativeAfterShutdownBytes'
    )
    $values = [ordered]@{}
    $zeroAllowedMetrics = @(
        'gcAllocBytesPerFrame',
        'nativePeakBytes',
        'nativeAfterShutdownBytes'
    )
    foreach ($metricName in $metricNames) {
        $conversionArguments = @{
            Value = Get-RequiredProperty -Value $metrics -Name $metricName -Description '目标平台指标'
            Description = $metricName
        }
        if ($zeroAllowedMetrics -contains $metricName) {
            $conversionArguments.AllowZero = $true
        }
        $values[$metricName] = ConvertTo-FiniteDouble `
            @conversionArguments
    }

    $targetBudgetMap = [ordered]@{
        mainThreadMedianMilliseconds = $MaxMainThreadMedianMilliseconds
        renderThreadMedianMilliseconds = $MaxRenderThreadMedianMilliseconds
        workerMedianMilliseconds = $MaxWorkerMedianMilliseconds
        gcAllocBytesPerFrame = $MaxGcAllocBytesPerFrame
        nativePeakBytes = $MaxNativePeakBytes
        nativeAfterShutdownBytes = $MaxNativeAfterShutdownBytes
    }
    foreach ($metricName in $metricNames) {
        $budgetChecks[$metricName] = [ordered]@{
            actual = $values[$metricName]
            maximum = $targetBudgetMap[$metricName]
            passed = $values[$metricName] -le $targetBudgetMap[$metricName]
        }
    }

    $artifacts += Get-ArtifactDescriptor `
        -Path $profilerFile `
        -Kind 'UnityProfilerRaw' `
        -AllowedExtensions @('.data', '.raw')
    Assert-BinaryEvidenceFile -Path $profilerFile -Description 'Unity Profiler 原始数据'
    $artifacts += Get-ArtifactDescriptor `
        -Path $analyzerFile `
        -Kind 'ProfileAnalyzer' `
        -AllowedExtensions @('.pdata')
    Assert-BinaryEvidenceFile -Path $analyzerFile -Description 'Profile Analyzer 数据'
    foreach ($snapshotFile in $snapshotFiles) {
        Assert-MemorySnapshotFormat -Path $snapshotFile
        $artifacts += Get-ArtifactDescriptor `
            -Path $snapshotFile `
            -Kind 'MemoryProfilerSnapshot' `
            -AllowedExtensions @('.snap')
    }
    $artifacts += Get-ArtifactDescriptor `
        -Path $metricsFile `
        -Kind 'TargetMetricsJson' `
        -AllowedExtensions @('.json') `
        -MinimumSizeBytes 256

    $targetMetrics = [ordered]@{
        deviceModel = $deviceModel
        operatingSystem = $operatingSystem
        buildProfile = $buildProfile
        buildNumber = $buildNumber
        sourceRevision = $sourceRevision
        sampleFrameCount = $sampleFrameCount
        captureStartedUtc = $started.ToUniversalTime().ToString('O')
        captureEndedUtc = $ended.ToUniversalTime().ToString('O')
        measurements = $values
    }
    if ($null -ne $cooldownEvidence) {
        $targetMetrics['cooldownEvidence'] = $cooldownEvidence
    }
    if ($null -ne $snapshotFinalizationEvidence) {
        $targetMetrics['snapshotFinalizationEvidence'] = $snapshotFinalizationEvidence
    }
}
elseif (-not [string]::IsNullOrWhiteSpace($MetricsPath) -or
    -not [string]::IsNullOrWhiteSpace($ProfilerDataPath) -or
    -not [string]::IsNullOrWhiteSpace($ProfileAnalyzerDataPath) -or
    $MemorySnapshotPaths.Count -gt 0) {
    throw 'Editor 基准模式不得混入目标平台采样文件；请指定对应 TargetPlatform。'
}

$allPassed = $true
foreach ($check in $budgetChecks.Values) {
    if (-not [bool]$check.passed) {
        $allPassed = $false
    }
}

if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = "Artifacts\Stage7\$TargetPlatform\performance-evidence.json"
}
$outputCandidate = if ([System.IO.Path]::IsPathRooted($OutputPath)) {
    [System.IO.Path]::GetFullPath($OutputPath)
}
else {
    [System.IO.Path]::GetFullPath((Join-Path $resolvedProject $OutputPath))
}
$allowedOutputRoot = [System.IO.Path]::GetFullPath((Join-Path $resolvedProject 'Artifacts\Stage7'))
$allowedPrefix = $allowedOutputRoot.TrimEnd([char[]]@('\', '/')) +
    [System.IO.Path]::DirectorySeparatorChar
if (-not $outputCandidate.StartsWith($allowedPrefix, [StringComparison]::OrdinalIgnoreCase)) {
    throw "性能证据输出必须位于 $allowedOutputRoot 内。"
}

$benchmarkItem = Get-Item -LiteralPath $benchmarkPath
$evidence = [ordered]@{
    schemaVersion = '1'
    generatedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    targetPlatform = $TargetPlatform
    unityVersion = $projectUnityVersion
    benchmark = [ordered]@{
        reportPath = Get-RepositoryRelativePath -Path $benchmarkPath
        reportSizeBytes = $benchmarkItem.Length
        reportSha256 = (Get-FileHash -LiteralPath $benchmarkPath -Algorithm SHA256).Hash.ToLowerInvariant()
        sourceRevision = $benchmarkSourceRevision
        workloadSeed = 20260827
        entityCount = $entityCount
        warmupCount = $warmupCount
        measurementCount = $measurementCount
        jobsSamplesMilliseconds = $jobsSamples
        managedSamplesMilliseconds = $managedSamples
        jobsMedianMilliseconds = $jobsMedian
        managedMedianMilliseconds = $managedMedian
        jobsToManagedRatio = $jobsToManagedRatio
        snapshotSha256 = $snapshotSha256
    }
    targetMetrics = $targetMetrics
    artifacts = $artifacts
    budgetChecks = $budgetChecks
    passed = $allPassed
}

$outputDirectory = Split-Path -Parent $outputCandidate
New-Item -ItemType Directory -Path $outputDirectory -Force | Out-Null
$evidence | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $outputCandidate -Encoding UTF8

if (-not $allPassed) {
    throw "阶段7性能预算未通过，完整证据已写入：$outputCandidate。"
}

Write-Output "[FRAMEWORK_STAGE7_PERFORMANCE_EVIDENCE_READY] platform=$TargetPlatform report=$outputCandidate"

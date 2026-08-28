[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$scriptRoot = Split-Path -Parent $MyInvocation.MyCommand.Path
$projectRoot = (Resolve-Path (Join-Path $scriptRoot '../..')).Path

function Read-JsonFile {
    param([Parameter(Mandatory = $true)][string]$RelativePath)

    $path = Join-Path $projectRoot $RelativePath
    if (-not (Test-Path -LiteralPath $path -PathType Leaf)) {
        throw "阶段7静态门禁缺少文件：$RelativePath"
    }

    return Get-Content -LiteralPath $path -Raw -Encoding UTF8 | ConvertFrom-Json
}

function Assert-NoForbiddenText {
    param(
        [Parameter(Mandatory = $true)][string]$Root,
        [Parameter(Mandatory = $true)][string[]]$Patterns,
        [Parameter(Mandatory = $true)][string[]]$Extensions
    )

    $absoluteRoot = Join-Path $projectRoot $Root
    $files = Get-ChildItem -LiteralPath $absoluteRoot -Recurse -File |
        Where-Object { $Extensions -contains $_.Extension } |
        Sort-Object FullName
    foreach ($file in $files) {
        $text = Get-Content -LiteralPath $file.FullName -Raw -Encoding UTF8
        foreach ($pattern in $Patterns) {
            if ($text.Contains($pattern)) {
                $relative = $file.FullName.Substring($projectRoot.Length + 1)
                throw "阶段7静态门禁发现禁止内容：$relative -> $pattern"
            }
        }
    }
}

$lockFile = Read-JsonFile 'Packages/packages-lock.json'
$burst = $lockFile.dependencies.'com.unity.burst'
$collections = $lockFile.dependencies.'com.unity.collections'
if ($null -eq $burst -or $burst.version -ne '1.8.30') {
    throw "Burst 锁定版本必须为 1.8.30。"
}

if ($null -eq $collections -or $collections.version -ne '6.5.0') {
    throw "Collections 实际锁定版本必须为 6.5.0。"
}

if ($null -ne $lockFile.dependencies.'com.unity.entities') {
    throw "阶段8默认关闭时不得解析 com.unity.entities。"
}

$manifest = Read-JsonFile 'Packages/manifest.json'
if ($null -ne $manifest.dependencies.'com.unity.entities') {
    throw "阶段8默认关闭时不得在 manifest 安装 com.unity.entities。"
}

$memoryProfiler = $lockFile.dependencies.'com.unity.memoryprofiler'
if ($null -eq $memoryProfiler -or $memoryProfiler.version -ne '1.1.12') {
    throw 'Memory Profiler 锁定版本必须为 1.1.12。'
}

$profileAnalyzer = $lockFile.dependencies.'com.unity.performance.profile-analyzer'
if ($null -eq $profileAnalyzer -or $profileAnalyzer.version -ne '1.4.0') {
    throw 'Profile Analyzer 锁定版本必须为 1.4.0。'
}

$entitiesAsmdef = Read-JsonFile 'Assets/Game/AOT/Performance/Entities/TGF.Game.Performance.Entities.AOT.asmdef'
if ($entitiesAsmdef.name -ne 'TGF.Game.Performance.Entities.AOT' -or
    $entitiesAsmdef.defineConstraints.Count -ne 1 -or
    $entitiesAsmdef.defineConstraints[0] -ne 'TGF_ENABLE_ENTITIES') {
    throw "Entities AOT 骨架必须仅受 TGF_ENABLE_ENTITIES 约束。"
}

$hotUpdateForbidden = @(
    'Unity.Entities',
    'Unity.Burst',
    'Unity.Jobs',
    'Unity.Collections',
    'Unity.Mathematics',
    'NativeArray<',
    'NativeList<',
    'NativeHashMap<',
    'NativeParallelHashMap<',
    'JobHandle',
    'TGF.Game.Performance.Entities.AOT'
)
Assert-NoForbiddenText -Root 'Assets/Game/HotUpdate' -Patterns $hotUpdateForbidden -Extensions @('.cs', '.asmdef')

$contractsForbidden = @(
    'using Unity.Entities',
    'using Unity.Burst',
    'using Unity.Jobs',
    'using Unity.Collections',
    'NativeArray<',
    'NativeList<',
    'JobHandle'
)
Assert-NoForbiddenText -Root 'Assets/Game/AOT/Performance/Contracts' -Patterns $contractsForbidden -Extensions @('.cs')

$jobsRoot = Join-Path $projectRoot 'Assets/Game/AOT/Performance/Jobs'
$jobsText = (Get-ChildItem -LiteralPath $jobsRoot -Filter '*.cs' -File |
    Sort-Object FullName |
    ForEach-Object { Get-Content -LiteralPath $_.FullName -Raw -Encoding UTF8 }) -join "`n"
$requiredJobsTokens = @(
    '[BurstCompile]',
    'IJobParallelFor',
    'NativeParallelHashMap',
    'Allocator.Persistent',
    'CompleteActiveJob',
    'SortJob'
)
foreach ($token in $requiredJobsTokens) {
    if (-not $jobsText.Contains($token)) {
        throw "Jobs/Burst 实现缺少核心证据：$token"
    }
}

$windowsCaptureContract = Join-Path $scriptRoot 'Test-Stage7WindowsPlayerCaptureContract.ps1'
& $windowsCaptureContract -ProjectPath $projectRoot
if (-not $?) {
    throw '阶段7 Windows Player 真实性能采集契约未通过。'
}

$resourceStateContract = Join-Path $scriptRoot 'Test-Stage7ResourceState.ps1'
& $resourceStateContract -ProjectPath $projectRoot
if (-not $?) {
    throw '阶段7 Offline Player 资源账本 canonical 契约未通过。'
}

$windowsCaptureWatchdog = Join-Path $scriptRoot 'Test-Stage7WindowsPlayerCaptureWatchdog.ps1'
& $windowsCaptureWatchdog -ProjectPath $projectRoot
if (-not $?) {
    throw '阶段7 Windows Player 快照看门狗动态测试未通过。'
}

$captureCooldownEvidence = Join-Path $scriptRoot 'Test-Stage7CaptureCooldownEvidence.ps1'
& $captureCooldownEvidence
if (-not $?) {
    throw '阶段7 Windows Player 冷却证据动态测试未通过。'
}

$stage7Roots = @(
    'Assets/Game/AOT/Performance',
    'Assets/Game/Editor/Stage7',
    'Assets/Game/Tests/EditMode/Stage7',
    'Assets/Game/Tests/PlayMode/Stage7'
)
Assert-NoForbiddenText -Root $stage7Roots[0] -Patterns @('TODO', 'FIXME') -Extensions @('.cs')
Assert-NoForbiddenText -Root $stage7Roots[1] -Patterns @('TODO', 'FIXME') -Extensions @('.cs')
Assert-NoForbiddenText -Root $stage7Roots[2] -Patterns @('TODO', 'FIXME') -Extensions @('.cs')
Assert-NoForbiddenText -Root $stage7Roots[3] -Patterns @('TODO', 'FIXME') -Extensions @('.cs')

Write-Output '[FRAMEWORK_STAGE7_NON_UNITY_READY] 阶段7/8非 Unity 静态门禁通过。'

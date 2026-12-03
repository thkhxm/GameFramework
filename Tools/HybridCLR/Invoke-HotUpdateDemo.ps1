[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string]$UnityCommand = 'unity',
    [string]$DOTweenProConfiguredPackagePath = '',
    [ValidateRange(1025, 65535)]
    [int]$Port = 18765,
    [ValidateRange(300, 14400)]
    [int]$BuildTimeoutSeconds = 7200,
    [ValidateRange(30, 600)]
    [int]$PlayerTimeoutSeconds = 180,
    [switch]$SkipBuild,
    [switch]$ResumeDataV2Only
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$demoProfileId = 'stage3-hotupdate-demo'
$demoVersionV1 = 'stage3-demo-v1'
$demoVersionV2 = 'stage3-demo-v2'
$demoDataPackageVersionV2 = 'stage3-demo-data-v2'
$demoConfigDataVersionV2 = '1.0.1'
$demoConfigMinimumClientVersionV2 = '1.0.0'
$demoStarterItemCountV2 = 20
$demoContentMarkerV2 = '阶段三 ContentPackage 远端更新标记 v2。'
$resumeCheckpointRevision = '8135b5a9339b523418c686802603be3f6e6a0d0e'
$resumePriorCheckpointRevision = '2e959fdeb298546e0f451a6fe884a9bf61fa23a7'
$resumePlayerSourceRevision = '05eb1ef07443bc43670a773b4f14c3cd6679fada'
$resumePlayerSha256 = '6a3b0d154531e7f2ca5e6d4167a1f1b190fe38ad97ec9d580d222adcc9f20492'
$resumePlayerDirectorySha256 = 'bbe249f7787f4917cd1e978948a499f511a1d3f5b31fff3063ce7a2829ed7e99'
$resumeManifestFileSha256 = '1c98775384cef05f255417c72142078507978ba3f0edd304cc1e1f4971cf9117'
$resumeManifestSha256 = '5d57ff99359ee81a75ec85a77984aff6e0891cdbb0b93bfe7951bf6bf2452f6f'
$resumePriorDemoBuildSha256 = 'f00722d89c4e5829065323e0a50cf8ceda63ac1232292ccd39b6d14e9ae4ebae'
$resumePriorToolingSha256 = '7933a2c3dec071371ec8ec2bf266da272cdd231be5546ef86addb5bb619e2f59'
$resumePriorEmptyConfigContentSha256 = 'e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855'
$resumeTransactionAuditSha256 = 'c6ec6abe4afa7b3c06e3f8fa9fd90a1626de7c7a8e0e2b53ede6732b38fa383b'
$packageNames = @(
    'BootstrapPackage',
    'CodePackage',
    'ConfigPackage',
    'LocalizationPackage',
    'ContentPackage',
    'PlatformPackage'
)
$resumeV1Fingerprints = @{
    BootstrapPackage = '6fd144b37dc20d416abfb353f7bf37e20c0942c2039e8c1d1a9c4a9e1d3fbe17'
    CodePackage = '0365bcfbf4749928ccfb3cc4e8f5298b610745876e8f0bb3b90672773e3fd678'
    ConfigPackage = '5f729295ce57b257bf13a657921b96b3ac9babf325a9c376af91c92d9adfade2'
    LocalizationPackage = 'ac79d128968bb84ddcddb5ab3405b886cba5fc2842cfae65988d38978d5e5d94'
    ContentPackage = '1441e17689ecaa9ae93b1c3733018d828754ccf513805d43ed2f940a67992015'
    PlatformPackage = 'fe00a9abc18844a750a9d3e659207aedfbe398a0bd79a08236cba23ce5bbe889'
}
$resumeV2CodeFingerprint = '0546a4d8364429301a0a6461eb6c680c2c1b25dc4417708aa677df33c69fc08b'
$resumeDataV2Fingerprints = @{
    BootstrapPackage = '6fd144b37dc20d416abfb353f7bf37e20c0942c2039e8c1d1a9c4a9e1d3fbe17'
    CodePackage = '0365bcfbf4749928ccfb3cc4e8f5298b610745876e8f0bb3b90672773e3fd678'
    ConfigPackage = '73d796f8164a142af6dfb0415503dd7c3a8527edd06c46149e609084aee15838'
    LocalizationPackage = 'ac79d128968bb84ddcddb5ab3405b886cba5fc2842cfae65988d38978d5e5d94'
    ContentPackage = '5d5c415af6065b84c94257a55855271cb60b25ee60b966d062d0b321a4a5be3f'
    PlatformPackage = 'fe00a9abc18844a750a9d3e659207aedfbe398a0bd79a08236cba23ce5bbe889'
}

function Resolve-ChildPath {
    param([string]$Path, [string]$AllowedRoot)

    $resolvedPath = [IO.Path]::GetFullPath($Path)
    $resolvedRoot = [IO.Path]::GetFullPath($AllowedRoot)
    if ([string]::Equals($resolvedRoot, [IO.Path]::GetPathRoot($resolvedRoot), [StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝把文件系统根目录作为允许根目录：$resolvedRoot"
    }

    $resolvedRoot = $resolvedRoot.TrimEnd([char[]]@('\', '/'))
    if (
        [string]::Equals($resolvedPath, $resolvedRoot, [StringComparison]::OrdinalIgnoreCase) -or
        -not $resolvedPath.StartsWith($resolvedRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)
    ) {
        throw "拒绝操作允许根目录之外的路径：$resolvedPath"
    }

    return $resolvedPath
}

function Reset-Directory {
    param([string]$Path, [string]$AllowedRoot)

    $resolved = Resolve-ChildPath -Path $Path -AllowedRoot $AllowedRoot
    if (Test-Path -LiteralPath $resolved) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }

    New-Item -ItemType Directory -Path $resolved -Force | Out-Null
    return $resolved
}

function Copy-DirectoryContents {
    param([string]$Source, [string]$Destination)

    if (-not (Test-Path -LiteralPath $Source -PathType Container)) {
        throw "复制源目录不存在：$Source"
    }

    foreach ($item in Get-ChildItem -LiteralPath $Source -Force) {
        Copy-Item -LiteralPath $item.FullName -Destination $Destination -Recurse -Force
    }
}

function Get-GitHead {
    param([string]$Root)

    $head = (& git -C $Root rev-parse HEAD).Trim()
    if ($LASTEXITCODE -ne 0 -or $head -notmatch '^[0-9a-f]{40}$') {
        throw '无法取得当前 Git HEAD，拒绝生成未绑定 sourceRevision 的热更新演示。'
    }

    return $head
}

function Get-UnityCliPath {
    param([string]$CommandName)

    $command = Get-Command -Name $CommandName -CommandType Application -ErrorAction Stop
    $path = $command.Source
    $version = (& $path --version).Trim()
    if ($LASTEXITCODE -ne 0 -or $version -cnotin @('1.0.0-beta.6', '1.2.0')) {
        throw "阶段三演示要求 Unity CLI 1.0.0-beta.6 或 1.2.0，当前结果为：$version"
    }

    return $path
}

function ConvertFrom-KeyValueEvidence {
    param([string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "缺少阶段三演示构建证据：$Path"
    }

    $record = @{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        $separator = $line.IndexOf('=')
        if ($separator -gt 0) {
            $record[$line.Substring(0, $separator)] = $line.Substring($separator + 1)
        }
    }
    return $record
}

function Require-Record {
    param([hashtable]$Record, [string]$Name)

    if (-not $Record.ContainsKey($Name) -or [string]::IsNullOrWhiteSpace([string]$Record[$Name])) {
        throw "阶段三演示构建证据缺少字段：$Name"
    }
    return [string]$Record[$Name]
}

function Assert-RemoteLayout {
    param([string]$Root, [switch]$CodeV2, [switch]$DataV2)

    if ($CodeV2 -and $DataV2) {
        throw '远端布局校验不能同时声明 CodePackage v2 与数据包 v2。'
    }

    if (-not (Test-Path -LiteralPath $Root -PathType Container)) {
        throw "远端包目录不存在：$Root"
    }

    $actual = @(Get-ChildItem -LiteralPath $Root -Directory | ForEach-Object { $_.Name } | Sort-Object)
    $expected = @($packageNames | Sort-Object)
    if ((Compare-Object $expected $actual) -or @(Get-ChildItem -LiteralPath $Root -File).Count -ne 0) {
        throw "远端目录必须且只能包含六个包：$Root"
    }

    foreach ($packageName in $packageNames) {
        $versionPath = Join-Path $Root "$packageName\$packageName.version"
        if (-not (Test-Path -LiteralPath $versionPath -PathType Leaf)) {
            throw "远端包缺少版本文件：$versionPath"
        }
        $expectedVersion = if ($CodeV2 -and $packageName -eq 'CodePackage') {
            $demoVersionV2
        }
        elseif ($DataV2 -and ($packageName -eq 'ConfigPackage' -or $packageName -eq 'ContentPackage')) {
            $demoDataPackageVersionV2
        }
        else {
            $demoVersionV1
        }
        $actualVersion = (Get-Content -LiteralPath $versionPath -Raw).Trim()
        if ($actualVersion -cne $expectedVersion) {
            throw "远端包版本不正确：$packageName 期望 $expectedVersion，实际 $actualVersion"
        }
    }
}

function Get-DirectoryFingerprint {
    param([string]$Path)

    $resolved = (Resolve-Path -LiteralPath $Path).Path
    $lines = foreach ($file in Get-ChildItem -LiteralPath $resolved -File -Recurse | Sort-Object FullName) {
        $relative = [IO.Path]::GetRelativePath($resolved, $file.FullName).Replace('\', '/')
        $hash = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$relative|$($file.Length)|$hash"
    }
    $content = (($lines -join [Environment]::NewLine) + [Environment]::NewLine)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString($sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($content)))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
}

function Assert-OnlyCodePackageChanged {
    param([string]$V1Root, [string]$V2Root)

    foreach ($packageName in $packageNames) {
        $v1Hash = Get-DirectoryFingerprint (Join-Path $V1Root $packageName)
        $v2Hash = Get-DirectoryFingerprint (Join-Path $V2Root $packageName)
        if ($packageName -eq 'CodePackage' -and $v1Hash -eq $v2Hash) {
            throw 'CodePackage v2 与 v1 指纹相同，未产生可验证的代码替换。'
        }
        if ($packageName -ne 'CodePackage' -and $v1Hash -ne $v2Hash) {
            throw "v1 到 v2 之间不允许修改 $packageName。"
        }
    }
}

function Assert-OnlyConfigAndContentPackagesChanged {
    param([string]$V1Root, [string]$DataV2Root)

    foreach ($packageName in $packageNames) {
        $v1Hash = Get-DirectoryFingerprint (Join-Path $V1Root $packageName)
        $dataV2Hash = Get-DirectoryFingerprint (Join-Path $DataV2Root $packageName)
        $mustChange = $packageName -eq 'ConfigPackage' -or $packageName -eq 'ContentPackage'
        if ($mustChange -and $v1Hash -eq $dataV2Hash) {
            throw "配置与普通资源远端变体未实际替换 $packageName。"
        }
        if (-not $mustChange -and $v1Hash -ne $dataV2Hash) {
            throw "配置与普通资源远端变体不允许修改 $packageName。"
        }
    }
}

function Assert-FileSha256 {
    param([string]$Path, [string]$Expected, [string]$Label)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "$Label 不存在：$Path"
    }
    $actual = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actual -cne $Expected) {
        throw "$Label SHA-256 不匹配：期望 $Expected，实际 $actual"
    }
}

function Get-ResumeToolingSha256 {
    param([string]$ProjectRoot)

    $relativePaths = @(
        'Assets/Game/Editor/Stage3/Stage3HotUpdateDemoBuilder.cs',
        'Assets/Game/Tests/EditMode/Stage3/Stage3HotUpdateDemoBuildTests.cs',
        'Tools/HybridCLR/Invoke-HotUpdateDemo.ps1',
        'Tools/Luban/Config/luban.conf',
        'Tools/Luban/Scripts/Invoke-Luban.ps1'
    )
    $lines = foreach ($relativePath in $relativePaths) {
        $path = Join-Path $ProjectRoot $relativePath
        $item = Get-Item -LiteralPath $path
        $hash = (Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash.ToLowerInvariant()
        "$relativePath|$($item.Length)|$hash"
    }
    $content = (($lines -join [Environment]::NewLine) + [Environment]::NewLine)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return ([BitConverter]::ToString(
            $sha256.ComputeHash([Text.Encoding]::UTF8.GetBytes($content))
        )).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
}

function Assert-ResumeOwnedChanges {
    param([string]$ProjectRoot)

    $allowed = @(
        'Assets/Game/Editor/Stage3/Stage3HotUpdateDemoBuilder.cs',
        'Assets/Game/Tests/EditMode/Stage3/Stage3HotUpdateDemoBuildTests.cs',
        'Tools/HybridCLR/Invoke-HotUpdateDemo.ps1',
        'Tools/Luban/Config/luban.conf',
        'Tools/Luban/Scripts/Invoke-Luban.ps1',
        'DEVELOPMENT_STATUS.md'
    )
    $changed = @(& git -C $ProjectRoot diff --name-only $resumePlayerSourceRevision --)
    if ($LASTEXITCODE -ne 0) {
        throw '无法核对续建相对 Player 源码提交的受控差异。'
    }
    $untracked = @(& git -C $ProjectRoot ls-files --others --exclude-standard)
    if ($LASTEXITCODE -ne 0) {
        throw '无法核对续建工作树的未跟踪文件。'
    }
    $unexpected = @(
        @($changed + $untracked) |
            ForEach-Object { ([string]$_).Replace('\', '/') } |
            Where-Object { $_ -and $_ -notin $allowed } |
            Sort-Object -Unique
    )
    if ($unexpected.Count -ne 0) {
        throw "续建现场包含未获授权的源码或工具差异：$($unexpected -join ', ')"
    }
}

function Assert-NoResumeProcessOrPort {
    param([string]$ProjectRoot, [string]$PlayerPath, [int]$Port)

    $listeners = @(Get-NetTCPConnection -State Listen -LocalPort $Port -ErrorAction SilentlyContinue)
    if ($listeners.Count -ne 0) {
        throw "续建专用端口 $Port 已被监听，拒绝复用不明服务。"
    }

    $owned = @(Get-CimInstance Win32_Process | Where-Object {
        $_.ProcessId -ne $PID -and -not [string]::IsNullOrWhiteSpace([string]$_.CommandLine) -and (
            ([string]$_.ExecutablePath -ieq $PlayerPath) -or
            (([string]$_.Name -ieq 'Unity.exe') -and ([string]$_.CommandLine).Contains($ProjectRoot)) -or
            (([string]$_.Name -match '^python') -and
                ([string]$_.CommandLine).Contains('http.server') -and
                ([string]$_.CommandLine).Contains($Port.ToString()))
        )
    })
    if ($owned.Count -ne 0) {
        throw "续建现场仍有相关 Player、Unity 或 HTTP 服务进程：$($owned.ProcessId -join ', ')"
    }
}

function Reset-DemoEvidence {
    param([string]$EvidenceRoot, [string]$LogsRoot, [switch]$PreserveBuildLogs)

    $resolved = Resolve-ChildPath -Path $EvidenceRoot -AllowedRoot $LogsRoot
    New-Item -ItemType Directory -Path $resolved -Force | Out-Null
    foreach ($item in Get-ChildItem -LiteralPath $resolved -Force) {
        if ($PreserveBuildLogs -and $item.Name -in @('build.log', 'resume-build.log')) {
            continue
        }
        $child = Resolve-ChildPath -Path $item.FullName -AllowedRoot $resolved
        Remove-Item -LiteralPath $child -Recurse -Force
    }
}

function Assert-ResumeBaseline {
    param(
        [string]$ProjectRoot,
        [string]$PlayerPath,
        [string]$RemoteV1,
        [string]$RemoteV2,
        [string]$RemoteDataV2,
        [string]$PriorDemoBuildRecord,
        [string]$EmbeddedManifestPath,
        [int]$Port
    )

    if ($Port -ne 28765) {
        throw "data-v2 续建必须复用 Player 内嵌端口 28765，实际为 $Port。"
    }
    $head = Get-GitHead -Root $ProjectRoot
    if ($head -cne $resumeCheckpointRevision) {
        throw "data-v2 续建 HEAD 不匹配：期望 $resumeCheckpointRevision，实际 $head"
    }
    Assert-ResumeOwnedChanges -ProjectRoot $ProjectRoot
    Assert-NoResumeProcessOrPort -ProjectRoot $ProjectRoot -PlayerPath $PlayerPath -Port $Port
    Assert-FileSha256 -Path $PlayerPath -Expected $resumePlayerSha256 -Label '唯一 Player'
    $playerDirectory = Split-Path -Parent $PlayerPath
    $playerDirectoryHash = Get-DirectoryFingerprint -Path $playerDirectory
    if ($playerDirectoryHash -cne $resumePlayerDirectorySha256) {
        throw "Player 目录指纹不匹配：期望 $resumePlayerDirectorySha256，实际 $playerDirectoryHash"
    }
    Assert-FileSha256 -Path $EmbeddedManifestPath -Expected $resumeManifestFileSha256 -Label 'Player 内嵌清单'
    $manifest = Get-Content -LiteralPath $EmbeddedManifestPath -Raw | ConvertFrom-Json
    if (
        [string]$manifest.manifestSha256 -cne $resumeManifestSha256 -or
        [string]$manifest.sourceRevision -cne $resumePlayerSourceRevision -or
        [string]$manifest.profileId -cne $demoProfileId -or
        [string]$manifest.primaryResourceUrl -cne "http://127.0.0.1:$Port"
    ) {
        throw 'Player 内嵌清单身份、源码绑定或本地资源地址不匹配。'
    }

    Assert-RemoteLayout -Root $RemoteV1
    Assert-RemoteLayout -Root $RemoteV2 -CodeV2
    Assert-RemoteLayout -Root $RemoteDataV2 -DataV2
    foreach ($packageName in $packageNames) {
        $v1 = Get-DirectoryFingerprint (Join-Path $RemoteV1 $packageName)
        $v2 = Get-DirectoryFingerprint (Join-Path $RemoteV2 $packageName)
        $pending = Get-DirectoryFingerprint (Join-Path $RemoteDataV2 $packageName)
        if ($v1 -cne $resumeV1Fingerprints[$packageName]) {
            throw "v1 $packageName 指纹不匹配。"
        }
        $expectedV2 = if ($packageName -eq 'CodePackage') {
            $resumeV2CodeFingerprint
        }
        else {
            $resumeV1Fingerprints[$packageName]
        }
        if ($v2 -cne $expectedV2) {
            throw "v2 $packageName 指纹不匹配。"
        }
        if ($pending -cne $resumeDataV2Fingerprints[$packageName]) {
            throw "已迁移的失败 data-v2 $packageName 指纹不匹配。"
        }
    }

    Assert-FileSha256 -Path $PriorDemoBuildRecord -Expected $resumePriorDemoBuildSha256 -Label '已迁移的失败续建记录'
    $priorRecord = ConvertFrom-KeyValueEvidence -Path $PriorDemoBuildRecord
    $expectedPriorRecord = @{
        playerSha256 = $resumePlayerSha256
        playerBuildCount = '1'
        profile = $demoProfileId
        dataPackageVersionV2 = $demoDataPackageVersionV2
        dataConfigContentSha256V2 = $resumePriorEmptyConfigContentSha256
        embeddedManifestSha256 = $resumeManifestSha256
        sourceRevision = $resumePlayerSourceRevision
        resumeRevision = $resumePriorCheckpointRevision
        resumeToolingSha256 = $resumePriorToolingSha256
    }
    foreach ($name in $expectedPriorRecord.Keys) {
        if ((Require-Record $priorRecord $name) -cne $expectedPriorRecord[$name]) {
            throw "已迁移的失败续建记录字段 $name 不匹配。"
        }
    }

    $auditPath = Join-Path $ProjectRoot 'Artifacts\Stage9\AC4\transaction-audit.json'
    Assert-FileSha256 -Path $auditPath -Expected $resumeTransactionAuditSha256 -Label '原事务审计'
    foreach ($missingPath in @(
        (Join-Path $ProjectRoot 'Logs\Stage3Validation\HotUpdateDemo\summary.txt'),
        (Join-Path $ProjectRoot 'Logs\Stage3Validation\HotUpdateDemo\v1-result.txt'),
        (Join-Path $ProjectRoot 'Logs\Stage3Validation\HotUpdateDemo\v2-result.txt'),
        (Join-Path $ProjectRoot 'Logs\Stage3Validation\HotUpdateDemo\data-v2-result.txt')
    )) {
        if (Test-Path -LiteralPath $missingPath) {
            throw "续建前不应存在最终或运行证据：$missingPath"
        }
    }

    return Get-ResumeToolingSha256 -ProjectRoot $ProjectRoot
}

function Get-TraceDelta {
    param([string]$Before, [string]$After)

    if ($After.Length -lt $Before.Length) {
        throw '本地 HTTP 服务日志长度倒退，拒绝将不确定请求记录作为验收证据。'
    }
    return $After.Substring($Before.Length)
}

function Get-ServerTrace {
    param([string]$OutputPath, [string]$ErrorPath)

    $output = if (Test-Path -LiteralPath $OutputPath) { Get-Content -LiteralPath $OutputPath -Raw } else { '' }
    $error = if (Test-Path -LiteralPath $ErrorPath) { Get-Content -LiteralPath $ErrorPath -Raw } else { '' }
    return $output + $error
}

function Wait-Player {
    param($Process, [string]$Label)

    if (-not $Process.WaitForExit($PlayerTimeoutSeconds * 1000)) {
        Stop-Process -Id $Process.Id -Force
        $Process.WaitForExit()
        throw "$Label 超过 $PlayerTimeoutSeconds 秒未退出，已终止本脚本创建的 Player 进程 $($Process.Id)。"
    }
    return $Process.ExitCode
}

function Invoke-DemoPlayer {
    param(
        [string]$Label,
        [string]$ExpectedBehavior,
        [string]$ExpectedCodeVersion,
        [string]$PlayerPath,
        [string]$StateRoot,
        [string]$EvidenceRoot,
        $Manifest,
        [string]$PlayerHash
    )

    $resultPath = Join-Path $EvidenceRoot "$Label-result.txt"
    $logPath = Join-Path $EvidenceRoot "$Label-player.log"
    $stdoutPath = Join-Path $EvidenceRoot 'server.stdout.log'
    $stderrPath = Join-Path $EvidenceRoot 'server.stderr.log'
    $beforeTrace = Get-ServerTrace -OutputPath $stdoutPath -ErrorPath $stderrPath
    $arguments = @(
        '-batchmode',
        '-nographics',
        '-stage3StateRoot',
        $StateRoot,
        '-stage3DemoExpectedBehavior',
        $ExpectedBehavior,
        '-stage3DemoResult',
        $resultPath,
        '-logFile',
        $logPath
    )
    $process = Start-Process -FilePath $PlayerPath -ArgumentList $arguments -PassThru -WindowStyle Hidden
    try {
        $exitCode = Wait-Player -Process $process -Label "CodePackage $Label Player"
    }
    finally {
        $process.Dispose()
    }

    if ($exitCode -ne 0 -or -not (Test-Path -LiteralPath $resultPath -PathType Leaf) -or -not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
        throw "CodePackage $Label Player 验收失败，退出码：$exitCode，日志：$logPath"
    }

    $result = Get-Content -LiteralPath $resultPath -Raw
    if (
        $result -notmatch [regex]::Escape('[STAGE3_CODE_SWAP_ACCEPTED]') -or
        $result -notmatch [regex]::Escape("expected=$ExpectedBehavior") -or
        $result -notmatch [regex]::Escape("actual=$ExpectedBehavior")
    ) {
        throw "CodePackage $Label 行为验收失败：$resultPath"
    }

    $log = Get-Content -LiteralPath $logPath -Raw
    $identityMarker = "[FRAMEWORK_RUNTIME_BUILD_IDENTITY_READY] profile=$demoProfileId manifest=$($Manifest.manifestSha256)"
    $codeMarker = "[STAGE3_HYBRIDCLR_LOAD_OK] 已加载代码版本 $ExpectedCodeVersion"
    if ($log -notmatch [regex]::Escape($identityMarker) -or $log -notmatch [regex]::Escape($codeMarker)) {
        throw "CodePackage $Label Player 未绑定内嵌清单或未加载期望代码版本：$logPath"
    }
    if ($log -match 'Crash!!!|A crash has been intercepted|is corrupted!|\[Position out of bounds!\]|Assertion failed|Fatal Error') {
        throw "CodePackage $Label Player 日志包含崩溃、损坏或断言证据：$logPath"
    }

    Start-Sleep -Milliseconds 200
    $afterTrace = Get-ServerTrace -OutputPath $stdoutPath -ErrorPath $stderrPath
    if ($afterTrace.Length -lt $beforeTrace.Length -or $afterTrace.Substring($beforeTrace.Length) -notmatch 'CodePackage') {
        throw "CodePackage $Label 未通过内嵌 BuildManifest 向本轮本地 HTTP 服务发起请求。"
    }

    $binding = @(
        '[STAGE3_PLAYER_RUN_BOUND]'
        "label=$Label"
        "player=$PlayerPath"
        "playerSha256=$PlayerHash"
        "profile=$($Manifest.profileId)"
        "manifestSha256=$($Manifest.manifestSha256)"
        "resourceMode=$($Manifest.resourceMode)"
        "resourceVersion=$($Manifest.resourceVersion)"
        "expectedCodeVersion=$ExpectedCodeVersion"
        "expectedBehavior=$ExpectedBehavior"
    ) -join [Environment]::NewLine
    $binding | Set-Content -LiteralPath (Join-Path $EvidenceRoot "$Label-binding.txt") -Encoding utf8NoBOM
}

function Assert-RemotePackageVersion {
    param([string]$Root, [string]$PackageName, [string]$ExpectedVersion)

    $versionPath = Join-Path $Root "$PackageName\$PackageName.version"
    if (-not (Test-Path -LiteralPath $versionPath -PathType Leaf)) {
        throw "远端包缺少版本文件：$versionPath"
    }
    $actualVersion = (Get-Content -LiteralPath $versionPath -Raw).Trim()
    if ($actualVersion -cne $ExpectedVersion) {
        throw "远端包版本不正确：$PackageName 期望 $ExpectedVersion，实际 $actualVersion"
    }
}

function Move-RequiredDirectory {
    param(
        [string]$Source,
        [string]$Destination,
        [string]$SourceRoot,
        [string]$DestinationRoot
    )

    $resolvedSource = Resolve-ChildPath -Path $Source -AllowedRoot $SourceRoot
    $resolvedDestination = Resolve-ChildPath -Path $Destination -AllowedRoot $DestinationRoot
    if (-not (Test-Path -LiteralPath $resolvedSource -PathType Container)) {
        throw "待移动目录不存在：$resolvedSource"
    }
    if (Test-Path -LiteralPath $resolvedDestination) {
        throw "移动目标已存在，拒绝覆盖：$resolvedDestination"
    }

    $parent = Split-Path -Parent $resolvedDestination
    New-Item -ItemType Directory -Path $parent -Force | Out-Null
    Move-Item -LiteralPath $resolvedSource -Destination $resolvedDestination
}

function Restore-BackupPackageDirectory {
    param(
        [string]$Target,
        [string]$Backup,
        [string]$LiveRoot,
        [string]$StageRoot
    )

    $resolvedTarget = Resolve-ChildPath -Path $Target -AllowedRoot $LiveRoot
    $resolvedBackup = Resolve-ChildPath -Path $Backup -AllowedRoot $StageRoot
    if (-not (Test-Path -LiteralPath $resolvedBackup -PathType Container)) {
        return
    }
    if (Test-Path -LiteralPath $resolvedTarget) {
        Remove-Item -LiteralPath $resolvedTarget -Recurse -Force
    }
    Move-RequiredDirectory -Source $resolvedBackup -Destination $resolvedTarget -SourceRoot $StageRoot -DestinationRoot $LiveRoot
}

function Switch-ConfigAndContentPackages {
    param([string]$LiveRoot, [string]$DataV2Root, [string]$DemoRoot)

    Assert-RemoteLayout -Root $LiveRoot
    Assert-RemoteLayout -Root $DataV2Root -DataV2
    $stageRoot = Reset-Directory -Path (Join-Path $DemoRoot 'Remote\data-switch-stage') -AllowedRoot $DemoRoot
    $stagedRoot = Join-Path $stageRoot 'replacement'
    $backupRoot = Join-Path $stageRoot 'baseline'
    New-Item -ItemType Directory -Path $stagedRoot -Force | Out-Null
    New-Item -ItemType Directory -Path $backupRoot -Force | Out-Null
    foreach ($packageName in @('ConfigPackage', 'ContentPackage')) {
        $source = Join-Path $DataV2Root $packageName
        $destination = Join-Path $stagedRoot $packageName
        Copy-DirectoryContents -Source $source -Destination (New-Item -ItemType Directory -Path $destination -Force).FullName
    }
    Assert-RemotePackageVersion -Root $stagedRoot -PackageName 'ConfigPackage' -ExpectedVersion $demoDataPackageVersionV2
    Assert-RemotePackageVersion -Root $stagedRoot -PackageName 'ContentPackage' -ExpectedVersion $demoDataPackageVersionV2

    $configTarget = Join-Path $LiveRoot 'ConfigPackage'
    $contentTarget = Join-Path $LiveRoot 'ContentPackage'
    $configBackup = Join-Path $backupRoot 'ConfigPackage'
    $contentBackup = Join-Path $backupRoot 'ContentPackage'
    $configReplacement = Join-Path $stagedRoot 'ConfigPackage'
    $contentReplacement = Join-Path $stagedRoot 'ContentPackage'
    try {
        Move-RequiredDirectory -Source $configTarget -Destination $configBackup -SourceRoot $LiveRoot -DestinationRoot $stageRoot
        Move-RequiredDirectory -Source $contentTarget -Destination $contentBackup -SourceRoot $LiveRoot -DestinationRoot $stageRoot
        Move-RequiredDirectory -Source $configReplacement -Destination $configTarget -SourceRoot $stageRoot -DestinationRoot $LiveRoot
        Move-RequiredDirectory -Source $contentReplacement -Destination $contentTarget -SourceRoot $stageRoot -DestinationRoot $LiveRoot
        Assert-RemoteLayout -Root $LiveRoot -DataV2
    }
    catch {
        $restoreFailure = $null
        try {
            Restore-BackupPackageDirectory -Target $configTarget -Backup $configBackup -LiveRoot $LiveRoot -StageRoot $stageRoot
            Restore-BackupPackageDirectory -Target $contentTarget -Backup $contentBackup -LiveRoot $LiveRoot -StageRoot $stageRoot
            Assert-RemoteLayout -Root $LiveRoot
        }
        catch {
            $restoreFailure = $_
        }
        if ($null -ne $restoreFailure) {
            throw "配置与普通资源远端切换失败，且无法恢复原有 live 包目录：$($_.Exception)；恢复错误：$($restoreFailure.Exception)"
        }
        throw
    }
}

function Invoke-RemoteDataUpdatePlayer {
    param(
        [string]$PlayerPath,
        [string]$StateRoot,
        [string]$EvidenceRoot,
        [string]$LiveRoot,
        [string]$DataV2Root,
        [string]$DemoRoot,
        $Manifest,
        [string]$PlayerHash
    )

    $resultPath = Join-Path $EvidenceRoot 'data-v2-result.txt'
    $readyPath = Join-Path $EvidenceRoot 'data-v2-ready.txt'
    $proceedPath = Join-Path $EvidenceRoot 'data-v2-proceed.txt'
    $logPath = Join-Path $EvidenceRoot 'data-v2-player.log'
    $stdoutPath = Join-Path $EvidenceRoot 'server.stdout.log'
    $stderrPath = Join-Path $EvidenceRoot 'server.stderr.log'
    $beforeTrace = Get-ServerTrace -OutputPath $stdoutPath -ErrorPath $stderrPath
    $arguments = @(
        '-batchmode',
        '-nographics',
        '-stage3StateRoot',
        $StateRoot,
        '-stage3RemoteConfigPackageVersion',
        $demoDataPackageVersionV2,
        '-stage3RemoteContentPackageVersion',
        $demoDataPackageVersionV2,
        '-stage3RemoteConfigDataVersion',
        $demoConfigDataVersionV2,
        '-stage3RemoteConfigContentSha256',
        $script:remoteConfigContentSha256V2,
        '-stage3RemoteContentMarker',
        ('"' + $demoContentMarkerV2 + '"'),
        '-stage3RemoteStarterItemCount',
        $demoStarterItemCountV2.ToString(),
        '-stage3RemoteUpdateReady',
        $readyPath,
        '-stage3RemoteUpdateProceed',
        $proceedPath,
        '-stage3RemoteUpdateResult',
        $resultPath,
        '-logFile',
        $logPath
    )
    $process = Start-Process -FilePath $PlayerPath -ArgumentList $arguments -PassThru -WindowStyle Hidden
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds($PlayerTimeoutSeconds)
        while (-not (Test-Path -LiteralPath $readyPath -PathType Leaf)) {
            $process.Refresh()
            if ($process.HasExited) {
                throw "配置与普通资源更新 Player 在写入基线就绪标记前退出，退出码：$($process.ExitCode)"
            }
            if ([DateTime]::UtcNow -ge $deadline) {
                throw "配置与普通资源更新 Player 未在 $PlayerTimeoutSeconds 秒内完成基线启动。"
            }
            Start-Sleep -Milliseconds 100
        }

        $readyTrace = Get-ServerTrace -OutputPath $stdoutPath -ErrorPath $stderrPath
        $baselineRequestTrace = Get-TraceDelta -Before $beforeTrace -After $readyTrace
        if ($baselineRequestTrace -notmatch 'ConfigPackage' -or $baselineRequestTrace -notmatch 'ContentPackage') {
            throw '配置与普通资源更新 Player 的基线启动未命中本轮本地 HTTP 服务器的 ConfigPackage 与 ContentPackage。'
        }

        Switch-ConfigAndContentPackages -LiveRoot $LiveRoot -DataV2Root $DataV2Root -DemoRoot $DemoRoot
        '[STAGE3_REMOTE_UPDATE_PROCEED]' | Set-Content -LiteralPath $proceedPath -Encoding utf8NoBOM
        $exitCode = Wait-Player -Process $process -Label 'ConfigPackage 与 ContentPackage 远端更新 Player'
    }
    finally {
        $process.Dispose()
    }

    if ($exitCode -ne 0 -or -not (Test-Path -LiteralPath $resultPath -PathType Leaf) -or -not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
        throw "配置与普通资源更新 Player 验收失败，退出码：$exitCode，日志：$logPath"
    }

    $resultText = Get-Content -LiteralPath $resultPath -Raw
    $result = ConvertFrom-KeyValueEvidence -Path $resultPath
    if (
        $resultText -notmatch [regex]::Escape('[STAGE3_REMOTE_CONFIG_CONTENT_UPDATE_ACCEPTED]') -or
        (Require-Record $result 'configPackageVersion') -cne $demoDataPackageVersionV2 -or
        (Require-Record $result 'contentPackageVersion') -cne $demoDataPackageVersionV2 -or
        (Require-Record $result 'configDataVersion') -cne $demoConfigDataVersionV2 -or
        (Require-Record $result 'configContentSha256') -cne $script:remoteConfigContentSha256V2 -or
        (Require-Record $result 'starterItemCount') -cne $demoStarterItemCountV2.ToString() -or
        (Require-Record $result 'contentMarker') -cne $demoContentMarkerV2
    ) {
        throw "配置与普通资源更新 Player 未返回受控远端数据证据：$resultPath"
    }

    $log = Get-Content -LiteralPath $logPath -Raw
    $identityMarker = "[FRAMEWORK_RUNTIME_BUILD_IDENTITY_READY] profile=$demoProfileId manifest=$($Manifest.manifestSha256)"
    if (
        $log -notmatch [regex]::Escape($identityMarker) -or
        $log -notmatch [regex]::Escape('[STAGE3_REMOTE_CONFIG_CONTENT_UPDATE_ACCEPTED]') -or
        $log -match 'Crash!!!|A crash has been intercepted|is corrupted!|\[Position out of bounds!\]|Assertion failed|Fatal Error'
    ) {
        throw "配置与普通资源更新 Player 日志缺少真实验收标记或包含崩溃证据：$logPath"
    }

    Start-Sleep -Milliseconds 200
    $afterTrace = Get-ServerTrace -OutputPath $stdoutPath -ErrorPath $stderrPath
    $updateRequestTrace = Get-TraceDelta -Before $readyTrace -After $afterTrace
    if ($updateRequestTrace -notmatch 'ConfigPackage' -or $updateRequestTrace -notmatch 'ContentPackage') {
        throw 'ConfigPackage 与 ContentPackage 切换后未命中本轮本地 HTTP 服务器。'
    }

    $binding = @(
        '[STAGE3_REMOTE_CONFIG_CONTENT_RUN_BOUND]'
        "player=$PlayerPath"
        "playerSha256=$PlayerHash"
        "profile=$($Manifest.profileId)"
        "manifestSha256=$($Manifest.manifestSha256)"
        "configPackageVersion=$demoDataPackageVersionV2"
        "contentPackageVersion=$demoDataPackageVersionV2"
        "configDataVersion=$demoConfigDataVersionV2"
        "configContentSha256=$script:remoteConfigContentSha256V2"
        "starterItemCount=$demoStarterItemCountV2"
        "contentMarker=$demoContentMarkerV2"
        'baselineRemoteRequests=ConfigPackage,ContentPackage'
        'updateRemoteRequests=ConfigPackage,ContentPackage'
    ) -join [Environment]::NewLine
    $binding | Set-Content -LiteralPath (Join-Path $EvidenceRoot 'data-v2-binding.txt') -Encoding utf8NoBOM
}

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
if (-not (Test-Path -LiteralPath (Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt') -PathType Leaf)) {
    throw "项目路径无效，缺少 ProjectVersion.txt：$resolvedProject"
}

$buildsRoot = [IO.Path]::GetFullPath((Join-Path $resolvedProject 'Builds'))
$demoRoot = [IO.Path]::GetFullPath((Join-Path $buildsRoot 'Stage3HotUpdateDemo'))
$playerPath = Join-Path $demoRoot 'Player\Framework.exe'
$remoteV1 = Join-Path $demoRoot 'Remote\v1'
$remoteV2 = Join-Path $demoRoot 'Remote\v2'
$remoteDataV2 = Join-Path $demoRoot 'Remote\data-v2'
$liveRoot = Join-Path $demoRoot 'Remote\live'
$logsRoot = [IO.Path]::GetFullPath((Join-Path $resolvedProject 'Logs\Stage3Validation'))
$evidenceRoot = Join-Path $logsRoot 'HotUpdateDemo'
$remoteUrl = "http://127.0.0.1:$($Port)"
$currentRevision = Get-GitHead -Root $resolvedProject
$sourceRevision = $currentRevision
$buildLog = Join-Path $evidenceRoot 'build.log'
$embeddedManifestPath = Join-Path $demoRoot 'Player\Framework_Data\StreamingAssets\tgf\BuildManifest.json'
$resumeToolingSha256 = ''
if ($ResumeDataV2Only -and $SkipBuild) {
    throw 'data-v2 续建入口与 -SkipBuild 互斥；必须先续建，再单独执行一次 -SkipBuild。'
}
if (-not $ResumeDataV2Only -and -not $SkipBuild) {
    $provisionArguments = @(
        '-NoProfile',
        '-File',
        (Join-Path $resolvedProject 'Tools\DOTween\Invoke-DOTweenProProvisioning.ps1'),
        '-ProjectPath',
        $resolvedProject,
        '-UnityCommand',
        $UnityCommand
    )
    if (-not [string]::IsNullOrWhiteSpace($DOTweenProConfiguredPackagePath)) {
        $provisionArguments += @(
            '-ConfiguredPackagePath',
            [IO.Path]::GetFullPath($DOTweenProConfiguredPackagePath))
    }
    & pwsh @provisionArguments
    if ($LASTEXITCODE -ne 0) {
        throw '阶段三热更新演示的 DOTween Pro 自动供给失败。'
    }
}
if ($ResumeDataV2Only) {
    $sourceRevision = $resumePlayerSourceRevision
    $resumeToolingSha256 = Assert-ResumeBaseline `
        -ProjectRoot $resolvedProject `
        -PlayerPath $playerPath `
        -RemoteV1 $remoteV1 `
        -RemoteV2 $remoteV2 `
        -RemoteDataV2 $remoteDataV2 `
        -PriorDemoBuildRecord (Join-Path $demoRoot 'demo-build.txt') `
        -EmbeddedManifestPath $embeddedManifestPath `
        -Port $Port
}
elseif ($SkipBuild) {
    $existingRecordPath = Join-Path $demoRoot 'demo-build.txt'
    $existingRecord = $null
    if (Test-Path -LiteralPath $existingRecordPath -PathType Leaf) {
        $existingRecord = ConvertFrom-KeyValueEvidence -Path $existingRecordPath
        $sourceRevision = Require-Record $existingRecord 'sourceRevision'
    }
    Assert-NoResumeProcessOrPort -ProjectRoot $resolvedProject -PlayerPath $playerPath -Port $Port
    if ($null -ne $existingRecord -and $existingRecord.ContainsKey('resumeRevision')) {
        Assert-FileSha256 -Path $playerPath -Expected $resumePlayerSha256 -Label '唯一 Player'
        if ((Get-DirectoryFingerprint -Path (Split-Path -Parent $playerPath)) -cne $resumePlayerDirectorySha256) {
            throw '运行前 Player 目录指纹与唯一交接现场不一致。'
        }
        Assert-FileSha256 -Path $embeddedManifestPath -Expected $resumeManifestFileSha256 -Label 'Player 内嵌清单'
    }
}
$environmentNames = @(
    'TGF_RESOURCE_PRIMARY_URL',
    'TGF_RESOURCE_FALLBACK_URL',
    'TGF_SERVER_ENDPOINT',
    'TGF_RESOURCE_VERSION',
    'TGF_CODE_VERSION',
    'TGF_SOURCE_REVISION',
    'TGF_BUILD_NUMBER',
    'TGF_CHANNEL',
    'TGF_STAGE3_RESUME_HEAD',
    'TGF_STAGE3_RESUME_SOURCE_REVISION',
    'TGF_STAGE3_RESUME_PLAYER_SHA256',
    'TGF_STAGE3_RESUME_MANIFEST_FILE_SHA256',
    'TGF_STAGE3_RESUME_MANIFEST_SHA256',
    'TGF_STAGE3_RESUME_DEMO_BUILD_SHA256',
    'TGF_STAGE3_RESUME_TOOLING_SHA256'
)
$previousEnvironment = @{}
foreach ($name in $environmentNames) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, [EnvironmentVariableTarget]::Process)
}

$server = $null
try {
    Reset-DemoEvidence `
        -EvidenceRoot $evidenceRoot `
        -LogsRoot $logsRoot `
        -PreserveBuildLogs:($ResumeDataV2Only -or $SkipBuild)
    [Environment]::SetEnvironmentVariable('TGF_RESOURCE_PRIMARY_URL', $remoteUrl, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_RESOURCE_FALLBACK_URL', $null, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_SERVER_ENDPOINT', $null, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_RESOURCE_VERSION', $demoVersionV1, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_CODE_VERSION', $demoVersionV1, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_SOURCE_REVISION', $sourceRevision, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_BUILD_NUMBER', "stage3-demo-$([DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))", [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_CHANNEL', $demoProfileId, [EnvironmentVariableTarget]::Process)
    if ($ResumeDataV2Only) {
        [Environment]::SetEnvironmentVariable('TGF_STAGE3_RESUME_HEAD', $currentRevision, [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable('TGF_STAGE3_RESUME_SOURCE_REVISION', $sourceRevision, [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable('TGF_STAGE3_RESUME_PLAYER_SHA256', $resumePlayerSha256, [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable('TGF_STAGE3_RESUME_MANIFEST_FILE_SHA256', $resumeManifestFileSha256, [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable('TGF_STAGE3_RESUME_MANIFEST_SHA256', $resumeManifestSha256, [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable('TGF_STAGE3_RESUME_DEMO_BUILD_SHA256', $resumePriorDemoBuildSha256, [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable('TGF_STAGE3_RESUME_TOOLING_SHA256', $resumeToolingSha256, [EnvironmentVariableTarget]::Process)
    }

    if ($ResumeDataV2Only) {
        $unityCliPath = Get-UnityCliPath -CommandName $UnityCommand
        $resumeLog = Join-Path $evidenceRoot 'resume-build.log'
        $startedAt = [DateTime]::UtcNow
        $unityArguments = @(
            'run',
            $resolvedProject,
            '--timeout',
            $BuildTimeoutSeconds.ToString(),
            '--non-interactive',
            '--format',
            'json',
            '--',
            '-disable-assembly-updater',
            '-nographics',
            '-executeMethod',
            'TGF.Game.Editor.Stage3.Stage3HotUpdateDemoBuilder.ResumeDataV2Build',
            '-logFile',
            $resumeLog
        )
        & $unityCliPath @unityArguments
        if ($LASTEXITCODE -ne 0) {
            throw "阶段三 data-v2 续建失败，退出码：$LASTEXITCODE，日志：$resumeLog"
        }
        if (-not (Test-Path -LiteralPath $resumeLog -PathType Leaf) -or (Get-Item -LiteralPath $resumeLog).LastWriteTimeUtc -lt $startedAt.AddSeconds(-2)) {
            throw "阶段三 data-v2 续建日志不存在或不是本轮生成：$resumeLog"
        }
        $resumeText = Get-Content -LiteralPath $resumeLog -Raw
        if ($resumeText -notmatch [regex]::Escape('[STAGE3_DEMO_DATA_V2_RESUME_READY]')) {
            throw "阶段三 data-v2 续建日志缺少成功标记：$resumeLog"
        }
        if ($resumeText -match [regex]::Escape('[STAGE3_DEMO_PLAYER_BUILD_SUCCEEDED]')) {
            throw 'data-v2 续建日志出现 Player 构建标记，拒绝接受第二个 Player。'
        }
    }
    elseif (-not $SkipBuild) {
        $unityCliPath = Get-UnityCliPath -CommandName $UnityCommand
        $startedAt = [DateTime]::UtcNow
        $unityArguments = @(
            'run',
            $resolvedProject,
            '--timeout',
            $BuildTimeoutSeconds.ToString(),
            '--non-interactive',
            '--format',
            'json',
            '--',
            '-disable-assembly-updater',
            '-nographics',
            '-executeMethod',
            'TGF.Game.Editor.Stage3.Stage3HotUpdateDemoBuilder.BuildDemo',
            '-logFile',
            $buildLog
        )
        & $unityCliPath @unityArguments
        if ($LASTEXITCODE -ne 0) {
            throw "阶段三同一 Player 热更演示构建失败，退出码：$LASTEXITCODE，日志：$buildLog"
        }
        if (-not (Test-Path -LiteralPath $buildLog -PathType Leaf) -or (Get-Item -LiteralPath $buildLog).LastWriteTimeUtc -lt $startedAt.AddSeconds(-2)) {
            throw "阶段三演示构建日志不存在或不是本轮生成：$buildLog"
        }

        $buildText = Get-Content -LiteralPath $buildLog -Raw
        if ($buildText -notmatch [regex]::Escape('[STAGE3_DEMO_BUILD_READY]')) {
            throw "阶段三演示构建日志缺少成功标记：$buildLog"
        }
        if ([regex]::Matches($buildText, [regex]::Escape('[STAGE3_DEMO_PLAYER_BUILD_SUCCEEDED]')).Count -ne 1) {
            throw '阶段三演示本轮必须且只能构建一次 Player。'
        }
    }

    foreach ($required in @($playerPath, $remoteV1, $remoteV2, $remoteDataV2)) {
        if (-not (Test-Path -LiteralPath $required)) {
            throw "演示产物不存在：$required"
        }
    }

    $record = ConvertFrom-KeyValueEvidence -Path (Join-Path $demoRoot 'demo-build.txt')
    $expectedRecord = @{
        playerBuildCount = '1'
        profile = $demoProfileId
        resourceMode = 'HostPlayMode'
        serverEnvironment = 'Development'
        resourceVersionV1 = $demoVersionV1
        codeVersionV1 = $demoVersionV1
        codeVersionV2 = $demoVersionV2
        dataPackageVersionV2 = $demoDataPackageVersionV2
        dataConfigVersionV2 = $demoConfigDataVersionV2
        dataMinimumClientVersionV2 = $demoConfigMinimumClientVersionV2
        dataStarterItemCountV2 = $demoStarterItemCountV2.ToString()
        dataContentMarkerV2 = $demoContentMarkerV2
        compatibilityPackageCount = '6'
        sourceRevision = $sourceRevision
    }
    foreach ($name in $expectedRecord.Keys) {
        if ((Require-Record $record $name) -cne $expectedRecord[$name]) {
            throw "阶段三演示构建证据字段 $name 不匹配。"
        }
    }
    if ($ResumeDataV2Only -or $record.ContainsKey('resumeRevision')) {
        $expectedToolingSha256 = Get-ResumeToolingSha256 -ProjectRoot $resolvedProject
        if (
            (Require-Record $record 'resumeRevision') -cne $resumeCheckpointRevision -or
            (Require-Record $record 'resumeToolingSha256') -cne $expectedToolingSha256
        ) {
            throw 'data-v2 续建记录未绑定固定检查点或当前受控构建工具字节。'
        }
    }
    if (
        [IO.Path]::GetFullPath((Require-Record $record 'player')) -cne [IO.Path]::GetFullPath($playerPath) -or
        [IO.Path]::GetFullPath((Require-Record $record 'remoteV1')) -cne [IO.Path]::GetFullPath($remoteV1) -or
        [IO.Path]::GetFullPath((Require-Record $record 'remoteV2')) -cne [IO.Path]::GetFullPath($remoteV2) -or
        [IO.Path]::GetFullPath((Require-Record $record 'remoteDataV2')) -cne [IO.Path]::GetFullPath($remoteDataV2)
    ) {
        throw '阶段三演示构建证据路径不匹配。'
    }
    $script:remoteConfigContentSha256V2 = Require-Record $record 'dataConfigContentSha256V2'
    if ($script:remoteConfigContentSha256V2 -notmatch '^[0-9a-f]{64}$') {
        throw '阶段三远端 ConfigPackage 变体内容哈希无效。'
    }

    $playerDirectory = Split-Path -Parent $playerPath
    $playerName = [IO.Path]::GetFileNameWithoutExtension($playerPath)
    $embeddedManifestPath = Join-Path $playerDirectory "$($playerName)_Data\StreamingAssets\tgf\BuildManifest.json"
    if (-not (Test-Path -LiteralPath $embeddedManifestPath -PathType Leaf)) {
        throw "Player 未嵌入 BuildManifest：$embeddedManifestPath"
    }
    $manifest = Get-Content -LiteralPath $embeddedManifestPath -Raw | ConvertFrom-Json
    foreach ($pair in @{
        profileId = $demoProfileId
        target = 'Windows64'
        resourceMode = 'HostPlayMode'
        serverEnvironment = 'Development'
        logLevel = 'Trace'
        resourceVersion = $demoVersionV1
        codeVersion = $demoVersionV1
        sourceRevision = $sourceRevision
    }.GetEnumerator()) {
        if ([string]$manifest.($pair.Key) -cne $pair.Value) {
            throw "Player 内嵌 BuildManifest 字段 $($pair.Key) 不匹配。"
        }
    }
    if (
        ([string]$manifest.primaryResourceUrl).TrimEnd('/') -cne $remoteUrl.TrimEnd('/') -or
        -not [string]::IsNullOrWhiteSpace([string]$manifest.fallbackResourceUrl) -or
        -not [string]::IsNullOrWhiteSpace([string]$manifest.serverEndpoint) -or
        [string]$manifest.manifestSha256 -notmatch '^[0-9a-f]{64}$' -or
        [string]$manifest.manifestSha256 -cne (Require-Record $record 'embeddedManifestSha256')
    ) {
        throw 'Player 内嵌 BuildManifest 未绑定本轮 HostPlayMode 身份。'
    }
    $baselineConfigManifestPath = Join-Path $resolvedProject 'Assets\Game\Content\ConfigPackage\ConfigPackageManifest.json'
    $baselineConfigManifest = Get-Content -LiteralPath $baselineConfigManifestPath -Raw | ConvertFrom-Json
    if (
        [string]$manifest.configVersion -cne [string]$baselineConfigManifest.dataVersion -or
        [string]$manifest.configContentSha256 -cne [string]$baselineConfigManifest.contentHash -or
        [string]$manifest.configContentSha256 -notmatch '^[0-9a-f]{64}$'
    ) {
        throw '内嵌 BuildManifest 的基线 ConfigPackage 版本或内容哈希未严格匹配当前受控基线。'
    }

    Assert-RemoteLayout -Root $remoteV1
    Assert-RemoteLayout -Root $remoteV2 -CodeV2
    Assert-RemoteLayout -Root $remoteDataV2 -DataV2
    Assert-OnlyCodePackageChanged -V1Root $remoteV1 -V2Root $remoteV2
    Assert-OnlyConfigAndContentPackagesChanged -V1Root $remoteV1 -DataV2Root $remoteDataV2
    if ($ResumeDataV2Only) {
        if ((Get-FileHash -LiteralPath $playerPath -Algorithm SHA256).Hash.ToLowerInvariant() -cne $resumePlayerSha256) {
            throw 'data-v2 续建完成后唯一 Player SHA-256 发生变化。'
        }
        if ((Get-DirectoryFingerprint -Path (Split-Path -Parent $playerPath)) -cne $resumePlayerDirectorySha256) {
            throw 'data-v2 续建完成后 Player 目录指纹发生变化。'
        }
        Write-Output '[STAGE3_DEMO_DATA_V2_RESUME_READY]'
        return
    }
    Reset-Directory -Path $liveRoot -AllowedRoot $demoRoot | Out-Null
    Copy-DirectoryContents -Source $remoteV1 -Destination $liveRoot
    Assert-RemoteLayout -Root $liveRoot

    $stateRoot = Reset-Directory -Path (Join-Path $evidenceRoot 'state') -AllowedRoot $evidenceRoot
    $playerHashBefore = (Get-FileHash -LiteralPath $playerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($playerHashBefore -cne (Require-Record $record 'playerSha256')) {
        throw '当前 Player SHA-256 与构建时 v1/v2 证据不一致。'
    }

    $pythonCommands = @(Get-Command python -CommandType Application -ErrorAction Stop)
    $pythonCommand = $pythonCommands |
        Where-Object { $_.Source -notmatch '[\\/]WindowsApps[\\/]' } |
        Select-Object -First 1
    if ($null -eq $pythonCommand) {
        $pythonCommand = $pythonCommands | Select-Object -First 1
    }
    $python = [string]$pythonCommand.Source
    $pythonVersion = (& $python --version 2>&1 | Select-Object -First 1)
    $pythonSha256 = (Get-FileHash -LiteralPath $python -Algorithm SHA256).Hash.ToLowerInvariant()
    if (
        $LASTEXITCODE -ne 0 -or
        [string]$pythonVersion -cne 'Python 3.13.15' -or
        $pythonSha256 -cne '85b71d8c6ec1905935f74be0c9869aae198d00e98f39df699ec66f9c5a84cecd'
    ) {
        throw "无法执行本地 HTTP 服务所需 Python：$python"
    }
    $serverStdout = Join-Path $evidenceRoot 'server.stdout.log'
    $serverStderr = Join-Path $evidenceRoot 'server.stderr.log'
    $server = Start-Process -FilePath $python -ArgumentList @('-u', '-m', 'http.server', $Port, '--bind', '127.0.0.1', '--directory', $liveRoot) -PassThru -WindowStyle Hidden -RedirectStandardOutput $serverStdout -RedirectStandardError $serverStderr
    $serverReady = $false
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        $server.Refresh()
        if ($server.HasExited) {
            throw "本地 YooAsset 演示服务器提前退出，退出码：$($server.ExitCode)"
        }
        try {
            $response = Invoke-WebRequest -Uri "$remoteUrl/BootstrapPackage/BootstrapPackage.version" -UseBasicParsing -TimeoutSec 1
            $responseText = if ($response.Content -is [byte[]]) {
                [Text.Encoding]::UTF8.GetString([byte[]]$response.Content)
            }
            else {
                [string]$response.Content
            }
            if ($response.StatusCode -eq 200 -and $responseText.Trim() -ceq $demoVersionV1) {
                $serverReady = $true
                break
            }
        }
        catch {
            Start-Sleep -Milliseconds 100
        }
    }
    if (-not $serverReady) {
        throw "本地 YooAsset 演示服务器未能启动或未暴露 v1 内容：$remoteUrl"
    }

    try {
        Invoke-DemoPlayer -Label 'v1' -ExpectedBehavior 'hotupdate-code-v1' -ExpectedCodeVersion $demoVersionV1 -PlayerPath $playerPath -StateRoot $stateRoot -EvidenceRoot $evidenceRoot -Manifest $manifest -PlayerHash $playerHashBefore
        $liveCodePackage = Join-Path $liveRoot 'CodePackage'
        Reset-Directory -Path $liveCodePackage -AllowedRoot $liveRoot | Out-Null
        Copy-DirectoryContents -Source (Join-Path $remoteV2 'CodePackage') -Destination $liveCodePackage
        Assert-RemoteLayout -Root $liveRoot -CodeV2
        Invoke-DemoPlayer -Label 'v2' -ExpectedBehavior 'hotupdate-code-v2' -ExpectedCodeVersion $demoVersionV2 -PlayerPath $playerPath -StateRoot $stateRoot -EvidenceRoot $evidenceRoot -Manifest $manifest -PlayerHash $playerHashBefore

        Reset-Directory -Path $liveRoot -AllowedRoot $demoRoot | Out-Null
        Copy-DirectoryContents -Source $remoteV1 -Destination $liveRoot
        Assert-RemoteLayout -Root $liveRoot
        $dataStateRoot = Reset-Directory -Path (Join-Path $evidenceRoot 'data-state') -AllowedRoot $evidenceRoot
        Invoke-RemoteDataUpdatePlayer -PlayerPath $playerPath -StateRoot $dataStateRoot -EvidenceRoot $evidenceRoot -LiveRoot $liveRoot -DataV2Root $remoteDataV2 -DemoRoot $demoRoot -Manifest $manifest -PlayerHash $playerHashBefore
    }
    finally {
        if ($record.ContainsKey('resumeRevision')) {
            $cleanupFailures = @()
            try {
                Reset-Directory -Path $liveRoot -AllowedRoot $demoRoot | Out-Null
                Copy-DirectoryContents -Source $remoteV1 -Destination $liveRoot
                Assert-RemoteLayout -Root $liveRoot
            }
            catch {
                $cleanupFailures += "live 基线恢复失败：$($_.Exception.Message)"
            }

            try {
                $runtimeCache = Join-Path $playerDirectory "$($playerName)_Data\yoo"
                if (Test-Path -LiteralPath $runtimeCache) {
                    $resolvedRuntimeCache = Resolve-ChildPath -Path $runtimeCache -AllowedRoot $playerDirectory
                    Remove-Item -LiteralPath $resolvedRuntimeCache -Recurse -Force
                }
            }
            catch {
                $cleanupFailures += "Player 运行缓存清理失败：$($_.Exception.Message)"
            }

            if ($cleanupFailures.Count -ne 0) {
                throw "data-v2 三轮运行清理失败：$($cleanupFailures -join '；')"
            }
        }
    }

    $playerHashAfter = (Get-FileHash -LiteralPath $playerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($playerHashBefore -cne $playerHashAfter) {
        throw 'CodePackage、ConfigPackage 或 ContentPackage 替换期间 Player SHA-256 发生变化。'
    }
    if ($record.ContainsKey('resumeRevision')) {
        if ((Get-DirectoryFingerprint -Path (Split-Path -Parent $playerPath)) -cne $resumePlayerDirectorySha256) {
            throw '三轮运行后 Player 目录指纹发生变化。'
        }
    }

    $summary = @(
        '[STAGE3_SAME_PLAYER_CODE_SWAP_OK]'
        '[STAGE3_SAME_PLAYER_CONFIG_CONTENT_SWAP_OK]'
        "player=$playerPath"
        "playerSha256=$playerHashAfter"
        "profile=$($manifest.profileId)"
        "manifestSha256=$($manifest.manifestSha256)"
        "sourceRevision=$sourceRevision"
        "embeddedRemote=$([string]$manifest.primaryResourceUrl)"
        'behaviorBefore=hotupdate-code-v1'
        'behaviorAfter=hotupdate-code-v2'
        'codeVersionBefore=stage3-demo-v1'
        'codeVersionAfter=stage3-demo-v2'
        "remoteConfigPackageVersion=$demoDataPackageVersionV2"
        "remoteContentPackageVersion=$demoDataPackageVersionV2"
        "remoteConfigDataVersion=$demoConfigDataVersionV2"
        "remoteConfigContentSha256=$script:remoteConfigContentSha256V2"
        "remoteStarterItemCount=$demoStarterItemCountV2"
        "remoteContentMarker=$demoContentMarkerV2"
        "remoteDataBinding=$(Join-Path $evidenceRoot 'data-v2-binding.txt')"
        'rebuildBetweenRuns=false'
        'playerBuildCount=1'
        "v1Binding=$(Join-Path $evidenceRoot 'v1-binding.txt')"
        "v2Binding=$(Join-Path $evidenceRoot 'v2-binding.txt')"
    ) -join [Environment]::NewLine
    $summary | Set-Content -LiteralPath (Join-Path $evidenceRoot 'summary.txt') -Encoding utf8NoBOM
    Write-Output $summary
}
finally {
    if ($null -ne $server -and -not $server.HasExited) {
        Stop-Process -Id $server.Id -Force
        $server.WaitForExit()
    }
    if ($null -ne $server) {
        $server.Dispose()
    }
    foreach ($name in $environmentNames) {
        [Environment]::SetEnvironmentVariable($name, $previousEnvironment[$name], [EnvironmentVariableTarget]::Process)
    }
}

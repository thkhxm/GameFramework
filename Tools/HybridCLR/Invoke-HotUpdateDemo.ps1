[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,
    [string]$UnityCommand = 'unity',
    [ValidateRange(1025, 65535)]
    [int]$Port = 18765,
    [ValidateRange(300, 14400)]
    [int]$BuildTimeoutSeconds = 7200,
    [ValidateRange(30, 600)]
    [int]$PlayerTimeoutSeconds = 180,
    [switch]$SkipBuild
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
$packageNames = @(
    'BootstrapPackage',
    'CodePackage',
    'ConfigPackage',
    'LocalizationPackage',
    'ContentPackage',
    'PlatformPackage'
)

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
    if ($LASTEXITCODE -ne 0 -or $version -cne '1.0.0-beta.5') {
        throw "阶段三演示要求 Unity CLI 1.0.0-beta.5，当前结果为：$version"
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
        $demoContentMarkerV2,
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
$sourceRevision = Get-GitHead -Root $resolvedProject
$environmentNames = @(
    'TGF_RESOURCE_PRIMARY_URL',
    'TGF_RESOURCE_FALLBACK_URL',
    'TGF_SERVER_ENDPOINT',
    'TGF_RESOURCE_VERSION',
    'TGF_CODE_VERSION',
    'TGF_SOURCE_REVISION',
    'TGF_BUILD_NUMBER',
    'TGF_CHANNEL'
)
$previousEnvironment = @{}
foreach ($name in $environmentNames) {
    $previousEnvironment[$name] = [Environment]::GetEnvironmentVariable($name, [EnvironmentVariableTarget]::Process)
}

$server = $null
try {
    Reset-Directory -Path $evidenceRoot -AllowedRoot $logsRoot | Out-Null
    [Environment]::SetEnvironmentVariable('TGF_RESOURCE_PRIMARY_URL', $remoteUrl, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_RESOURCE_FALLBACK_URL', $null, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_SERVER_ENDPOINT', $null, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_RESOURCE_VERSION', $demoVersionV1, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_CODE_VERSION', $demoVersionV1, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_SOURCE_REVISION', $sourceRevision, [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_BUILD_NUMBER', "stage3-demo-$([DateTime]::UtcNow.ToString('yyyyMMddHHmmss'))", [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable('TGF_CHANNEL', $demoProfileId, [EnvironmentVariableTarget]::Process)

    $buildLog = Join-Path $evidenceRoot 'build.log'
    if (-not $SkipBuild) {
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
    if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace([string]$pythonVersion)) {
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

    $playerHashAfter = (Get-FileHash -LiteralPath $playerPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($playerHashBefore -cne $playerHashAfter) {
        throw 'CodePackage、ConfigPackage 或 ContentPackage 替换期间 Player SHA-256 发生变化。'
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

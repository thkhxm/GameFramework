[CmdletBinding()]
param(
    [ValidateSet(
        'development-windows',
        'release-windows',
        'development-android',
        'release-android',
        'release-ios',
        'webgl-minigame')]
    [string]$ProfileId = 'development-windows',

    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [ValidateLength(1, 128)]
    [ValidatePattern('^[A-Za-z0-9](?:[A-Za-z0-9._-]{0,126}[A-Za-z0-9])?\z')]
    [ValidateScript({
        $stem = ($_ -split '\.', 2)[0]
        if ($stem -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') {
            throw 'PackageVersion 不能使用 Windows 设备保留名。'
        }
        $true
    })]
    [string]$PackageVersion = 'ci-local',

    [ValidateRange(0, 99)]
    [int]$RequiredNodeMajor = 0,

    [switch]$RunNuGetCleanRestore,

    [switch]$RunNetworkIntegration,

    [switch]$RequirePlatformSmoke,

    [switch]$CleanAndroidInstall,

    [switch]$RunStage7WindowsPlayerCapture,

    [switch]$RunStage3SamePlayerDemo,

    [switch]$ArchiveExistingBuild,

    [switch]$RequireComplete,

    [switch]$AllowDirtyWorkspace,

    [switch]$SkipPlayerBuild,

    [switch]$SkipArchive
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$unityEvidenceSecurityModule = Join-Path `
    $PSScriptRoot `
    '..\Validation\UnityEvidenceSecurity.psm1'
Import-Module $unityEvidenceSecurityModule -Force

$trackedFileTransactionScript = Join-Path $PSScriptRoot 'FrameworkTrackedFileTransaction.ps1'
if (-not (Test-Path -LiteralPath $trackedFileTransactionScript -PathType Leaf)) {
    throw "缺少受跟踪文件事务实现：$trackedFileTransactionScript。"
}
. $trackedFileTransactionScript

$pathContractScript = Join-Path $PSScriptRoot 'FrameworkPathContracts.ps1'
if (-not (Test-Path -LiteralPath $pathContractScript -PathType Leaf)) {
    throw "缺少跨平台路径契约实现：$pathContractScript。"
}
. $pathContractScript
$script:frozenGitStatusExcludedRelativePaths = @(
    Get-FrameworkFrozenGitStatusExcludedRelativePaths)

function Invoke-Checked {
    param(
        [Parameter(Mandatory = $true)]
        [scriptblock]$Action,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    Write-Output "[CI_STEP_BEGIN] $Description"
    & $Action
    if ($LASTEXITCODE -ne 0) {
        throw "$Description 失败，退出码：$LASTEXITCODE。"
    }

    Write-Output "[CI_STEP_READY] $Description"
}

function Assert-SafeIdentityValue {
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$Value,

        [Parameter(Mandatory = $true)]
        [string]$Name
    )

    if ($Value -notmatch '^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$') {
        throw "$Name 必须由 1 到 128 个字母、数字、点、下划线或连字符组成，且首字符必须是字母或数字。"
    }
}

function Test-CleanWorkspace {
    $changes = @(Get-FrameworkGitStatus `
            -ProjectRoot $script:resolvedProject `
            -UntrackedFiles normal `
            -ExcludedRelativePaths $script:frozenGitStatusExcludedRelativePaths)

    return $changes.Count -eq 0
}

function Read-Stage3StrictEvidenceRecord {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string[]]$ExpectedFields,

        [Parameter(Mandatory = $true)]
        [string[]]$ExpectedMarkers,

        [Parameter(Mandatory = $true)]
        [DateTime]$NotBeforeUtc
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "阶段三同一 Player 演示缺少证据文件：$Path。"
    }
    $file = Get-Item -LiteralPath $Path
    if ($file.Length -le 0 -or $file.LastWriteTimeUtc -lt $NotBeforeUtc.AddSeconds(-2)) {
        throw "阶段三同一 Player 演示证据为空或不是本轮生成：$Path。"
    }

    $expectedFieldSet = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    foreach ($field in $ExpectedFields) {
        if (-not $expectedFieldSet.Add($field)) {
            throw "阶段三证据契约自身包含重复字段：$field。"
        }
    }

    $lines = @(Get-Content -LiteralPath $Path -Encoding UTF8)
    foreach ($marker in $ExpectedMarkers) {
        if (@($lines | Where-Object { $_ -ceq $marker }).Count -ne 1) {
            throw "阶段三证据必须且只能包含一次成功标记 $marker：$Path。"
        }
    }

    $record = [Collections.Generic.Dictionary[string, string]]::new(
        [StringComparer]::Ordinal)
    foreach ($line in $lines) {
        if ([string]::IsNullOrWhiteSpace($line)) {
            continue
        }
        if ($line.StartsWith('[', [StringComparison]::Ordinal)) {
            if ($ExpectedMarkers -cnotcontains $line) {
                throw "阶段三证据包含未声明标记 $line：$Path。"
            }
            continue
        }

        $separator = $line.IndexOf('=', [StringComparison]::Ordinal)
        if ($separator -le 0) {
            throw "阶段三证据包含无法解析的行：$line；文件：$Path。"
        }
        $name = $line.Substring(0, $separator)
        $value = $line.Substring($separator + 1)
        if (-not $expectedFieldSet.Contains($name)) {
            throw "阶段三证据包含额外字段 $name：$Path。"
        }
        if ($record.ContainsKey($name)) {
            throw "阶段三证据包含重复字段 $name：$Path。"
        }
        if ([string]::IsNullOrWhiteSpace($value)) {
            throw "阶段三证据字段 $name 为空：$Path。"
        }
        $record.Add($name, $value)
    }

    if ($record.Count -ne $expectedFieldSet.Count) {
        $missing = @($ExpectedFields | Where-Object { -not $record.ContainsKey($_) })
        throw "阶段三证据缺少字段：$($missing -join ', ')；文件：$Path。"
    }
    return $record
}

function Assert-Stage3SamePlayerDemoEvidence {
    param(
        [Parameter(Mandatory = $true)]
        [DateTime]$NotBeforeUtc,

        [Parameter(Mandatory = $true)]
        [string]$InvocationOutput
    )

    $codeMarker = '[STAGE3_SAME_PLAYER_CODE_SWAP_OK]'
    $dataMarker = '[STAGE3_SAME_PLAYER_CONFIG_CONTENT_SWAP_OK]'
    foreach ($marker in @($codeMarker, $dataMarker)) {
        if ([Regex]::Matches($InvocationOutput, [Regex]::Escape($marker)).Count -ne 1) {
            throw "阶段三同一 Player 演示标准输出必须且只能包含一次成功标记：$marker。"
        }
    }

    $demoRoot = Join-Path $script:resolvedProject 'Builds\Stage3HotUpdateDemo'
    $evidenceRoot = Join-Path $script:resolvedProject 'Logs\Stage3Validation\HotUpdateDemo'
    $playerPath = Join-Path $demoRoot 'Player\Framework.exe'
    $manifestPath = Join-Path `
        $demoRoot `
        'Player\Framework_Data\StreamingAssets\tgf\BuildManifest.json'
    $summaryPath = Join-Path $evidenceRoot 'summary.txt'
    $buildRecordPath = Join-Path $demoRoot 'demo-build.txt'
    $buildLogPath = Join-Path $evidenceRoot 'build.log'
    $v1BindingPath = Join-Path $evidenceRoot 'v1-binding.txt'
    $v2BindingPath = Join-Path $evidenceRoot 'v2-binding.txt'
    $dataBindingPath = Join-Path $evidenceRoot 'data-v2-binding.txt'

    $summary = Read-Stage3StrictEvidenceRecord `
        -Path $summaryPath `
        -ExpectedMarkers @($codeMarker, $dataMarker) `
        -NotBeforeUtc $NotBeforeUtc `
        -ExpectedFields @(
            'player', 'playerSha256', 'profile', 'manifestSha256', 'sourceRevision',
            'embeddedRemote', 'behaviorBefore', 'behaviorAfter', 'codeVersionBefore',
            'codeVersionAfter', 'remoteConfigPackageVersion', 'remoteContentPackageVersion',
            'remoteConfigDataVersion', 'remoteConfigContentSha256', 'remoteStarterItemCount',
            'remoteContentMarker', 'remoteDataBinding', 'rebuildBetweenRuns',
            'playerBuildCount', 'v1Binding', 'v2Binding')
    $buildRecord = Read-Stage3StrictEvidenceRecord `
        -Path $buildRecordPath `
        -ExpectedMarkers @('[STAGE3_DEMO_BUILD_READY]') `
        -NotBeforeUtc $NotBeforeUtc `
        -ExpectedFields @(
            'player', 'playerSha256', 'playerBuildCount', 'profile', 'resourceMode',
            'serverEnvironment', 'resourceVersionV1', 'codeVersionV1', 'codeVersionV2',
            'dataPackageVersionV2', 'dataConfigVersionV2', 'dataConfigContentSha256V2',
            'dataMinimumClientVersionV2', 'dataStarterItemCountV2', 'dataContentMarkerV2',
            'embeddedManifest', 'embeddedManifestSha256', 'sourceRevision',
            'compatibilityPackageCount', 'remoteV1', 'remoteV2', 'remoteDataV2', 'project')
    $v1Binding = Read-Stage3StrictEvidenceRecord `
        -Path $v1BindingPath `
        -ExpectedMarkers @('[STAGE3_PLAYER_RUN_BOUND]') `
        -NotBeforeUtc $NotBeforeUtc `
        -ExpectedFields @(
            'label', 'player', 'playerSha256', 'profile', 'manifestSha256',
            'resourceMode', 'resourceVersion', 'expectedCodeVersion', 'expectedBehavior')
    $v2Binding = Read-Stage3StrictEvidenceRecord `
        -Path $v2BindingPath `
        -ExpectedMarkers @('[STAGE3_PLAYER_RUN_BOUND]') `
        -NotBeforeUtc $NotBeforeUtc `
        -ExpectedFields @(
            'label', 'player', 'playerSha256', 'profile', 'manifestSha256',
            'resourceMode', 'resourceVersion', 'expectedCodeVersion', 'expectedBehavior')
    $dataBinding = Read-Stage3StrictEvidenceRecord `
        -Path $dataBindingPath `
        -ExpectedMarkers @('[STAGE3_REMOTE_CONFIG_CONTENT_RUN_BOUND]') `
        -NotBeforeUtc $NotBeforeUtc `
        -ExpectedFields @(
            'player', 'playerSha256', 'profile', 'manifestSha256', 'configPackageVersion',
            'contentPackageVersion', 'configDataVersion', 'configContentSha256',
            'starterItemCount', 'contentMarker', 'baselineRemoteRequests',
            'updateRemoteRequests')

    foreach ($requiredPath in @(
            $playerPath,
            $manifestPath,
            $buildLogPath,
            (Join-Path $evidenceRoot 'v1-result.txt'),
            (Join-Path $evidenceRoot 'v2-result.txt'),
            (Join-Path $evidenceRoot 'data-v2-result.txt'),
            (Join-Path $evidenceRoot 'v1-player.log'),
            (Join-Path $evidenceRoot 'v2-player.log'),
            (Join-Path $evidenceRoot 'data-v2-player.log'))) {
        if (-not (Test-Path -LiteralPath $requiredPath -PathType Leaf)) {
            throw "阶段三同一 Player 演示缺少本轮运行证据：$requiredPath。"
        }
        $requiredFile = Get-Item -LiteralPath $requiredPath
        if ($requiredFile.Length -le 0 -or
            $requiredFile.LastWriteTimeUtc -lt $NotBeforeUtc.AddSeconds(-2)) {
            throw "阶段三同一 Player 演示运行证据为空或不是本轮生成：$requiredPath。"
        }
    }

    $buildLog = Get-Content -LiteralPath $buildLogPath -Raw -Encoding UTF8
    if ([Regex]::Matches(
            $buildLog,
            [Regex]::Escape('[STAGE3_DEMO_PLAYER_BUILD_SUCCEEDED]')).Count -ne 1) {
        throw '阶段三同一 Player 演示本轮必须且只能真实构建一次 Player。'
    }

    foreach ($pathCheck in @(
            @($summary['player'], $playerPath, 'summary.player'),
            @($summary['remoteDataBinding'], $dataBindingPath, 'summary.remoteDataBinding'),
            @($summary['v1Binding'], $v1BindingPath, 'summary.v1Binding'),
            @($summary['v2Binding'], $v2BindingPath, 'summary.v2Binding'),
            @($buildRecord['player'], $playerPath, 'demo-build.player'),
            @($buildRecord['embeddedManifest'], $manifestPath, 'demo-build.embeddedManifest'),
            @($buildRecord['project'], $script:resolvedProject, 'demo-build.project'),
            @($v1Binding['player'], $playerPath, 'v1-binding.player'),
            @($v2Binding['player'], $playerPath, 'v2-binding.player'),
            @($dataBinding['player'], $playerPath, 'data-v2-binding.player'))) {
        try {
            $reportedPath = [IO.Path]::GetFullPath([string]$pathCheck[0])
            $expectedPath = [IO.Path]::GetFullPath([string]$pathCheck[1])
        }
        catch {
            throw "阶段三同一 Player 演示路径字段 $($pathCheck[2]) 无效。"
        }
        if (-not [string]::Equals(
                $reportedPath,
                $expectedPath,
                [StringComparison]::OrdinalIgnoreCase)) {
            throw "阶段三同一 Player 演示路径字段 $($pathCheck[2]) 不匹配。"
        }
    }

    if ($summary['profile'] -cne 'stage3-hotupdate-demo' -or
        $buildRecord['profile'] -cne 'stage3-hotupdate-demo' -or
        $summary['sourceRevision'] -cne $env:TGF_SOURCE_REVISION -or
        $buildRecord['sourceRevision'] -cne $env:TGF_SOURCE_REVISION -or
        $summary['playerBuildCount'] -cne '1' -or
        $buildRecord['playerBuildCount'] -cne '1' -or
        $summary['rebuildBetweenRuns'] -cne 'false' -or
        $summary['behaviorBefore'] -cne 'hotupdate-code-v1' -or
        $summary['behaviorAfter'] -cne 'hotupdate-code-v2' -or
        $summary['codeVersionBefore'] -cne 'stage3-demo-v1' -or
        $summary['codeVersionAfter'] -cne 'stage3-demo-v2' -or
        $summary['remoteConfigPackageVersion'] -cne 'stage3-demo-data-v2' -or
        $summary['remoteContentPackageVersion'] -cne 'stage3-demo-data-v2' -or
        $summary['remoteConfigDataVersion'] -cne '1.0.1' -or
        $summary['remoteConfigContentSha256'] -cnotmatch '^[0-9a-f]{64}$' -or
        $summary['remoteStarterItemCount'] -cne '20' -or
        $buildRecord['resourceMode'] -cne 'HostPlayMode' -or
        $buildRecord['serverEnvironment'] -cne 'Development' -or
        $buildRecord['dataConfigContentSha256V2'] -cne $summary['remoteConfigContentSha256'] -or
        $buildRecord['dataContentMarkerV2'] -cne $summary['remoteContentMarker']) {
        throw '阶段三同一 Player 演示的固定身份、版本、构建次数或无重建声明不匹配。'
    }

    $actualPlayerSha256 = (Get-FileHash -LiteralPath $playerPath -Algorithm SHA256).
        Hash.ToLowerInvariant()
    $playerShaValues = @(
        $summary['playerSha256'],
        $buildRecord['playerSha256'],
        $v1Binding['playerSha256'],
        $v2Binding['playerSha256'],
        $dataBinding['playerSha256'])
    if ($actualPlayerSha256 -cnotmatch '^[0-9a-f]{64}$' -or
        @($playerShaValues | Where-Object {
                [string]$_ -cne $actualPlayerSha256
            }).Count -gt 0) {
        throw '阶段三同一 Player 演示的初始构建、三轮运行、最终摘要与当前 EXE SHA-256 不一致。'
    }

    $manifest = Get-Content -LiteralPath $manifestPath -Raw -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    $manifestSha256 = [string]$manifest.manifestSha256
    $manifestShaValues = @(
        $summary['manifestSha256'],
        $buildRecord['embeddedManifestSha256'],
        $v1Binding['manifestSha256'],
        $v2Binding['manifestSha256'],
        $dataBinding['manifestSha256'])
    if ($manifestSha256 -cnotmatch '^[0-9a-f]{64}$' -or
        [string]$manifest.profileId -cne 'stage3-hotupdate-demo' -or
        [string]$manifest.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        @($manifestShaValues | Where-Object {
                [string]$_ -cne $manifestSha256
            }).Count -gt 0) {
        throw '阶段三同一 Player 演示的内嵌清单身份或跨证据摘要不一致。'
    }

    if ($v1Binding['label'] -cne 'v1' -or
        $v1Binding['profile'] -cne 'stage3-hotupdate-demo' -or
        $v1Binding['resourceMode'] -cne 'HostPlayMode' -or
        $v1Binding['expectedCodeVersion'] -cne 'stage3-demo-v1' -or
        $v1Binding['expectedBehavior'] -cne 'hotupdate-code-v1' -or
        $v2Binding['label'] -cne 'v2' -or
        $v2Binding['profile'] -cne 'stage3-hotupdate-demo' -or
        $v2Binding['resourceMode'] -cne 'HostPlayMode' -or
        $v2Binding['expectedCodeVersion'] -cne 'stage3-demo-v2' -or
        $v2Binding['expectedBehavior'] -cne 'hotupdate-code-v2' -or
        $dataBinding['profile'] -cne 'stage3-hotupdate-demo' -or
        $dataBinding['configPackageVersion'] -cne 'stage3-demo-data-v2' -or
        $dataBinding['contentPackageVersion'] -cne 'stage3-demo-data-v2' -or
        $dataBinding['configDataVersion'] -cne '1.0.1' -or
        $dataBinding['configContentSha256'] -cne $summary['remoteConfigContentSha256'] -or
        $dataBinding['starterItemCount'] -cne $summary['remoteStarterItemCount'] -or
        $dataBinding['contentMarker'] -cne $summary['remoteContentMarker']) {
        throw '阶段三代码、配置或普通资源切换绑定证据不匹配。'
    }

    Write-Output (
        "[FRAMEWORK_STAGE3_SAME_PLAYER_DEMO_READY] player=$playerPath " +
        "sha256=$actualPlayerSha256 sourceRevision=$($env:TGF_SOURCE_REVISION)")
}

function Assert-ReleaseAndroidDeviceEvidence {
    $evidenceRoot = Join-Path $script:resolvedProject 'Artifacts\AndroidDevice\release-android'
    $evidencePath = Join-Path $evidenceRoot 'device-verification.json'
    if (-not (Test-Path -LiteralPath $evidencePath -PathType Leaf)) {
        throw "Android 正式归档缺少设备证据清单：$evidencePath。"
    }

    try {
        $document = Get-Content -LiteralPath $evidencePath -Raw -Encoding UTF8 |
            ConvertFrom-Json -Depth 16
    }
    catch {
        throw "Android 正式设备证据清单无法解析：$evidencePath；$($_.Exception.Message)"
    }

    $expectedDeviceSerial = [string]$env:TGF_ANDROID_DEVICE_SERIAL
    if ([string]::IsNullOrWhiteSpace($expectedDeviceSerial)) {
        throw 'Android 正式最终归档缺少 TGF_ANDROID_DEVICE_SERIAL，无法绑定设备证据。'
    }
    $expectedCertificateSha256 = ([string]$env:TGF_ANDROID_CERTIFICATE_SHA256 -replace '[:\s]', '').
        ToLowerInvariant()
    if ($expectedCertificateSha256 -notmatch '^[0-9a-f]{64}$') {
        throw 'Android 正式最终归档缺少有效的发布证书 SHA-256 摘要。'
    }
    $expectedBundletoolVersion = '1.18.3'
    $expectedBundletoolSha256 = 'a099cfa1543f55593bc2ed16a70a7c67fe54b1747bb7301f37fdfd6d91028e29'

    if ([int]$document.schemaVersion -ne 1 -or
        [string]$document.profileId -cne 'release-android' -or
        [string]$document.packageVersion -cne $PackageVersion -or
        [string]$document.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$document.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$document.deviceSerial -cne $expectedDeviceSerial -or
        [string]$document.certificateSha256 -cne $expectedCertificateSha256 -or
        [string]$document.bundletoolVersion -cne $expectedBundletoolVersion -or
        [string]$document.bundletoolSha256 -cne $expectedBundletoolSha256 -or
        $document.deviceSmokeReady -isnot [bool] -or
        -not [bool]$document.deviceSmokeReady -or
        [string]$document.marker -cne '[FRAMEWORK_ANDROID_AAB_APKS_DEVICE_READY]') {
        throw 'Android 正式设备证据的身份、设备、证书、bundletool 或完整冒烟标记不匹配。'
    }

    $expectedEvidencePaths = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    $evidenceFilesByField = @{}
    [void]$expectedEvidencePaths.Add('device-verification.json')
    foreach ($entry in @(
            @('aabFile', 'aabSha256'),
            @('apksFile', 'apksSha256'),
            @('universalApkFile', 'universalApkSha256'),
            @('smokeLogFile', 'smokeLogSha256'),
            @('apksignerLogFile', 'apksignerLogSha256'),
            @('preparedManifestFile', 'preparedManifestSha256'))) {
        $relativePath = [string]$document.($entry[0])
        $expectedSha256 = [string]$document.($entry[1])
        if ([string]::IsNullOrWhiteSpace($relativePath) -or
            $expectedSha256 -cnotmatch '^[0-9a-f]{64}$' -or
            [IO.Path]::IsPathRooted($relativePath) -or
            $relativePath.Contains('..', [StringComparison]::Ordinal)) {
            throw "Android 正式设备证据字段 $($entry[0])/$($entry[1]) 无效。"
        }
        if (-not $expectedEvidencePaths.Add($relativePath.Replace('\', '/'))) {
            throw "Android 正式设备证据文件路径重复：$relativePath。"
        }

        $filePath = Assert-PathInsideRoot `
            -CandidatePath (Join-Path $evidenceRoot $relativePath) `
            -RootPath $evidenceRoot `
            -Description 'Android 正式设备证据文件'
        if (-not (Test-Path -LiteralPath $filePath -PathType Leaf) -or
            (Get-Item -LiteralPath $filePath).Length -le 0) {
            throw "Android 正式设备证据文件不存在或为空：$filePath。"
        }

        $actualSha256 = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($actualSha256 -cne $expectedSha256) {
            throw "Android 正式设备证据文件摘要不匹配：$filePath。"
        }

        $evidenceFilesByField[[string]$entry[0]] = $filePath
    }

    $actualEvidencePaths = @(Get-ChildItem -LiteralPath $evidenceRoot -File -Recurse |
        ForEach-Object {
            Get-SafeRelativePath `
                -RootPath $evidenceRoot `
                -FullPath $_.FullName `
                -Description 'Android 正式设备证据相对路径'
        })
    $unexpectedEvidencePaths = @($actualEvidencePaths |
        Where-Object { -not $expectedEvidencePaths.Contains($_) })
    if ($actualEvidencePaths.Count -ne $expectedEvidencePaths.Count -or
        $unexpectedEvidencePaths.Count -gt 0) {
        throw "Android 正式设备证据目录包含缺失、重复或多余文件：$($unexpectedEvidencePaths -join ', ')。"
    }

    $smokeLogPath = Join-Path $evidenceRoot ([string]$document.smokeLogFile)
    $smokeText = Get-Content -LiteralPath $smokeLogPath -Raw -Encoding UTF8
    $preparedManifestPath = Join-Path $evidenceRoot ([string]$document.preparedManifestFile)
    $preparedManifest = Get-Content -LiteralPath $preparedManifestPath -Raw -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    if ([string]$document.preparedManifestSelfSha256 -cnotmatch '^[0-9a-f]{64}$' -or
        [string]$preparedManifest.profileId -cne 'release-android' -or
        [string]$preparedManifest.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$preparedManifest.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$preparedManifest.resourceVersion -cne $PackageVersion -or
        [string]$preparedManifest.codeVersion -cne $PackageVersion -or
        [string]$preparedManifest.manifestSha256 -cne
            [string]$document.preparedManifestSelfSha256) {
        throw 'Android 正式设备证据中的准备清单身份或自摘要不匹配。'
    }

    $smokeIdentityTokens = @(
        "profileId=`"$($preparedManifest.profileId)`"",
        "target=`"$($preparedManifest.target)`"",
        "buildNumber=`"$($preparedManifest.buildNumber)`"",
        "sourceRevision=`"$($preparedManifest.sourceRevision)`"",
        "manifestSha256=`"$($preparedManifest.manifestSha256)`""
    )
    $smokeLines = @($smokeText -split "`r?`n")
    if ($smokeText.Contains('[FRAMEWORK_SMOKE_FAILED]', [StringComparison]::Ordinal)) {
        throw "Android 正式设备日志包含明确冒烟失败标记：$smokeLogPath。"
    }

    $structuredFailurePatterns = @(
        '^[\t ]*\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)',
        '^[\t ]*\d{2}-\d{2}[\t ]+\d{2}:\d{2}:\d{2}\.\d{3,6}[\t ]+\d+[\t ]+\d+[\t ]+[VDIWEFS][\t ]+Unity[\t ]*:[\t ]*\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)')
    foreach ($structuredFailurePattern in $structuredFailurePatterns) {
        $structuredFailureMatch = [regex]::Match(
            $smokeText,
            $structuredFailurePattern,
            [System.Text.RegularExpressions.RegexOptions]::Multiline -bor
            [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
        if ($structuredFailureMatch.Success) {
            $structuredFailureLine = 1 + [regex]::Matches(
                $smokeText.Substring(0, $structuredFailureMatch.Index),
                "`n").Count
            throw "Android 正式设备日志第 $structuredFailureLine 行包含 TGF 结构化 Error/Fatal/Critical 事件：$smokeLogPath。"
        }
    }

    $identityIndex = -1
    $messagePackAotIndex = -1
    $fullReadyIndex = -1
    $shutdownReadyIndex = -1
    for ($index = 0; $index -lt $smokeLines.Count; $index++) {
        $line = $smokeLines[$index]
        if ($identityIndex -lt 0 -and $line.Contains('[TGF]', [StringComparison]::Ordinal)) {
            $matchesIdentity = $true
            foreach ($token in $smokeIdentityTokens) {
                if (-not $line.Contains($token, [StringComparison]::Ordinal)) {
                    $matchesIdentity = $false
                    break
                }
            }
            if ($matchesIdentity) {
                $identityIndex = $index
            }
        }
        if ($messagePackAotIndex -lt 0 -and
            $line.Contains('[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]', [StringComparison]::Ordinal)) {
            $messagePackAotIndex = $index
        }
        if ($fullReadyIndex -lt 0 -and
            $line.Contains('[FRAMEWORK_SMOKE_FULL_READY]', [StringComparison]::Ordinal)) {
            $fullReadyIndex = $index
        }
        if ($shutdownReadyIndex -lt 0 -and
            $line.Contains('[FRAMEWORK_SMOKE_SHUTDOWN_READY]', [StringComparison]::Ordinal)) {
            $shutdownReadyIndex = $index
        }
    }
    if ($identityIndex -lt 0 -or
        $messagePackAotIndex -le $identityIndex -or
        $fullReadyIndex -le $messagePackAotIndex -or
        $shutdownReadyIndex -le $fullReadyIndex) {
        throw "Android 正式设备日志未按顺序携带本轮 BuildManifest 身份、MessagePack IL2CPP AOT、完整启动与安全关闭标记：$smokeLogPath。"
    }

    $buildAabPath = Join-Path $script:resolvedProject 'Builds\Release\Android\TGFFramework.aab'
    if (-not (Test-Path -LiteralPath $buildAabPath -PathType Leaf)) {
        throw "Android 正式最终归档缺少当前 AAB：$buildAabPath。"
    }
    $resolvedBuildAabPath = (Resolve-Path -LiteralPath $buildAabPath).Path
    $buildAabSha256 = (Get-FileHash -LiteralPath $resolvedBuildAabPath -Algorithm SHA256).
        Hash.ToLowerInvariant()
    if ($buildAabSha256 -cne [string]$document.aabSha256) {
        throw 'Android 当前 AAB 与 APKS/设备证据使用的 AAB 摘要不一致。'
    }

    $aabVerificationPath = Join-Path `
        $script:resolvedProject `
        'Artifacts\BuildReports\release-android-aab-verification.json'
    if (-not (Test-Path -LiteralPath $aabVerificationPath -PathType Leaf)) {
        throw "Android 正式最终归档缺少 AAB 签名复核报告：$aabVerificationPath。"
    }
    $aabVerification = Get-Content -LiteralPath $aabVerificationPath -Raw -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    $aabSignerCertificates = @($aabVerification.signerCertificateSha256)
    $aabAbis = @($aabVerification.abis)
    $reportedAabPath = if ([string]::IsNullOrWhiteSpace([string]$aabVerification.aabPath)) {
        string.Empty
    }
    else {
        [IO.Path]::GetFullPath([string]$aabVerification.aabPath)
    }
    if ([int]$aabVerification.schemaVersion -ne 1 -or
        [string]$aabVerification.profileId -cne 'release-android' -or
        [string]$aabVerification.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$aabVerification.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$aabVerification.manifestSha256 -cne [string]$preparedManifest.manifestSha256 -or
        $reportedAabPath -cne $resolvedBuildAabPath -or
        [string]$aabVerification.aabSha256 -cne $buildAabSha256 -or
        $aabVerification.trustedCertificateBound -isnot [bool] -or
        -not [bool]$aabVerification.trustedCertificateBound -or
        $aabSignerCertificates.Count -ne 1 -or
        [string]$aabSignerCertificates[0] -cne $expectedCertificateSha256 -or
        $aabAbis.Count -ne 1 -or
        [string]$aabAbis[0] -cne 'arm64-v8a') {
        throw 'Android 当前 AAB 的签名报告、证书、ARM64 IL2CPP、清单或构建身份不匹配。'
    }

    $apksPath = [string]$evidenceFilesByField['apksFile']
    $universalApkPath = [string]$evidenceFilesByField['universalApkFile']
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $apksArchive = [IO.Compression.ZipFile]::OpenRead($apksPath)
    try {
        $universalEntries = @($apksArchive.Entries | Where-Object {
                $_.FullName.Replace('\', '/') -ceq 'universal.apk' -and $_.Length -gt 0
            })
        if ($universalEntries.Count -ne 1) {
            throw "Android APKS 必须包含唯一非空 universal.apk，实际数量为 $($universalEntries.Count)。"
        }
        if ([long]$universalEntries[0].Length -ne
            [long](Get-Item -LiteralPath $universalApkPath).Length) {
            throw 'Android APKS 内 universal.apk 与设备证据 APK 的大小不一致。'
        }

        $entryStream = $universalEntries[0].Open()
        $sha256 = [Security.Cryptography.SHA256]::Create()
        try {
            $entrySha256 = [Convert]::ToHexString($sha256.ComputeHash($entryStream)).
                ToLowerInvariant()
        }
        finally {
            $sha256.Dispose()
            $entryStream.Dispose()
        }
        if ($entrySha256 -cne [string]$document.universalApkSha256) {
            throw 'Android APKS 内 universal.apk 与设备冒烟使用的 APK 摘要不一致。'
        }
    }
    finally {
        $apksArchive.Dispose()
    }

    $apksignerPath = [string]$env:TGF_APKSIGNER_PATH
    if ([string]::IsNullOrWhiteSpace($apksignerPath) -or
        -not (Test-Path -LiteralPath $apksignerPath -PathType Leaf)) {
        throw 'Android 正式最终归档缺少可执行的 TGF_APKSIGNER_PATH，无法复核 APKS 签名。'
    }
    $apksignerOutput = @(& $apksignerPath verify --verbose --print-certs $universalApkPath 2>&1 |
        ForEach-Object { $_.ToString() })
    if ($LASTEXITCODE -ne 0) {
        throw "Android 正式最终归档重新复核 universal.apk 签名失败：$($apksignerOutput -join [Environment]::NewLine)"
    }
    $certificateMatches = [Regex]::Matches(
        ($apksignerOutput -join [Environment]::NewLine),
        '(?im)^Signer #(?<signer>\d+) certificate SHA-256 digest:\s*(?<digest>[0-9a-f:]+)\s*$')
    if ($certificateMatches.Count -ne 1 -or
        ($certificateMatches[0].Groups['digest'].Value -replace '[^0-9A-Fa-f]', '').
            ToLowerInvariant() -cne $expectedCertificateSha256) {
        throw 'Android 正式最终归档的 universal.apk 签名者与受信发布证书不一致。'
    }

    return $evidenceRoot
}

function Remove-FreshArtifactTarget {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$AllowedRoot
    )

    $resolved = Assert-PathInsideRoot `
        -CandidatePath $Path `
        -RootPath $AllowedRoot `
        -Description '待刷新证据文件'
    if (Test-Path -LiteralPath $resolved) {
        if (-not (Test-Path -LiteralPath $resolved -PathType Leaf)) {
            throw "待刷新证据目标不是文件：$resolved。"
        }

        Remove-Item -LiteralPath $resolved -Force
    }
}

function Invoke-UnityMethod {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Method,

        [Parameter(Mandatory = $true)]
        [string]$LogName,

        [string[]]$ExtraArguments = @()
    )

    $logPath = Join-Path $script:logRoot $LogName
    Remove-FreshArtifactTarget -Path $logPath -AllowedRoot $script:logRoot
    $notBeforeUtc = [DateTime]::UtcNow.AddSeconds(-2)
    $arguments = @(
        'run',
        $script:resolvedProject,
        '--timeout',
        '1800',
        '--non-interactive',
        '--format',
        'json',
        '--',
        '-disable-assembly-updater',
        '-executeMethod',
        $Method,
        '-logFile',
        $logPath
    ) + $ExtraArguments
    try {
        Invoke-Checked -Description "Unity 方法 $Method" -Action {
            & unity @arguments
        }
    }
    finally {
        Protect-UnityEvidenceLog -Path $logPath -AllowedRoot $script:logRoot
    }

    if (-not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
        throw "Unity 方法未生成日志：$logPath。"
    }

    if ((Get-Item -LiteralPath $logPath).LastWriteTimeUtc -lt $notBeforeUtc) {
        throw "Unity 方法日志不是本轮新鲜证据：$logPath。"
    }
}

function Invoke-UnityTestSuite {
    param(
        [Parameter(Mandatory = $true)]
        [ValidateSet('EditMode', 'PlayMode')]
        [string]$Mode,

        [Parameter(Mandatory = $true)]
        [string]$ResultPath,

        [string[]]$RequiredSkippedFullName = @()
    )

    Remove-FreshArtifactTarget -Path $ResultPath -AllowedRoot $script:testRoot
    $notBeforeUtc = [DateTimeOffset]::UtcNow.AddSeconds(-2)
    Invoke-Checked -Description "全部 $Mode 测试" -Action {
        & unity test $script:resolvedProject `
            --mode $Mode `
            --timeout 1800 `
            --output $ResultPath `
            --report-format nunit `
            --non-interactive `
            --format json
    }

    $validatorArguments = @(
        '-NoProfile',
        '-File',
        (Join-Path $script:resolvedProject 'Tools\Validation\Test-NUnitReport.ps1'),
        '-ResultPath',
        $ResultPath,
        '-ExpectedPlatform',
        $Mode,
        '-NotBeforeUtc',
        $notBeforeUtc.ToString('o'),
        '-MinimumTotal',
        '1'
    )
    if ($RequiredSkippedFullName.Count -gt 0) {
        $validatorArguments += '-RequiredSkippedFullName'
        $validatorArguments += $RequiredSkippedFullName
    }

    Invoke-Checked -Description "$Mode NUnit XML 新鲜度、计数与忽略项门禁" -Action {
        & pwsh @validatorArguments
    }
}

function Assert-CleanTrackedWorkspace {
    $changes = @(Get-FrameworkGitStatus `
            -ProjectRoot $script:resolvedProject `
            -UntrackedFiles all `
            -ExcludedRelativePaths $script:frozenGitStatusExcludedRelativePaths)

    if ($changes.Count -ne 0) {
        throw "生成物与仓库基线不一致：`n$($changes -join "`n")"
    }
}

function Copy-RequiredFile {
    param(
        [Parameter(Mandatory = $true)]
        [string]$SourcePath,

        [Parameter(Mandatory = $true)]
        [string]$DestinationPath,

        [Parameter(Mandatory = $true)]
        [string]$StagingRoot
    )

    if (-not (Test-Path -LiteralPath $SourcePath -PathType Leaf)) {
        throw "发布归档缺少必需文件：$SourcePath。"
    }

    $destination = Assert-PathInsideRoot `
        -CandidatePath $DestinationPath `
        -RootPath $StagingRoot `
        -Description '发布归档目标文件'
    $destinationParent = Split-Path -Parent $destination
    New-Item -ItemType Directory -Path $destinationParent -Force | Out-Null
    Copy-Item -LiteralPath $SourcePath -Destination $destination -Force
}

function Copy-TreeFiles {
    param(
        [Parameter(Mandatory = $true)]
        [string]$SourceRoot,

        [Parameter(Mandatory = $true)]
        [string]$DestinationRoot,

        [Parameter(Mandatory = $true)]
        [string]$StagingRoot,

        [scriptblock]$Include = { $true }
    )

    if (-not (Test-Path -LiteralPath $SourceRoot -PathType Container)) {
        throw "发布归档缺少必需目录：$SourceRoot。"
    }

    $source = (Resolve-Path -LiteralPath $SourceRoot).Path.TrimEnd('\')
    $destination = Assert-PathInsideRoot `
        -CandidatePath $DestinationRoot `
        -RootPath $StagingRoot `
        -Description '发布归档目标目录'
    $files = @(Get-ChildItem -LiteralPath $source -File -Recurse |
        Where-Object { & $Include $_ })
    if ($files.Count -eq 0) {
        throw "发布归档目录没有符合条件的文件：$source。"
    }

    foreach ($file in $files) {
        $relativePath = Get-SafeRelativePath `
            -RootPath $source `
            -FullPath $file.FullName `
            -Description '发布归档源文件相对路径'
        Copy-RequiredFile `
            -SourcePath $file.FullName `
            -DestinationPath (Join-Path $destination $relativePath) `
            -StagingRoot $StagingRoot
    }
}

function Save-PreparedReleaseAndroidContent {
    if ($ProfileId -cne 'release-android') {
        throw '只有 release-android 可以生成跨设备门禁使用的准备内容快照。'
    }
    if (Test-Path -LiteralPath $script:preparedContentRoot) {
        throw "Android 准备内容快照已存在，拒绝混入旧产物：$($script:preparedContentRoot)。"
    }

    New-Item -ItemType Directory -Path $script:preparedContentRoot -Force | Out-Null
    Copy-RequiredFile `
        -SourcePath (Join-Path $script:resolvedProject 'Assets\Game\Content\BootstrapPackage\Build\BuildManifest.json') `
        -DestinationPath (Join-Path $script:preparedContentRoot 'Manifests\BootstrapPackage\BuildManifest.json') `
        -StagingRoot $script:preparedContentRoot
    Copy-RequiredFile `
        -SourcePath (Join-Path $script:resolvedProject 'Assets\StreamingAssets\tgf\BuildManifest.json') `
        -DestinationPath (Join-Path $script:preparedContentRoot 'Manifests\StreamingAssets\BuildManifest.json') `
        -StagingRoot $script:preparedContentRoot
    Copy-TreeFiles `
        -SourceRoot (Join-Path $script:resolvedProject 'Assets\Game\Content\CodePackage') `
        -DestinationRoot (Join-Path $script:preparedContentRoot 'Resources\CodePackageSource') `
        -StagingRoot $script:preparedContentRoot `
        -Include { param($file) -not $file.Name.EndsWith('.meta', [StringComparison]::OrdinalIgnoreCase) }
    Copy-TreeFiles `
        -SourceRoot (Join-Path $script:resolvedProject 'Logs\CI\TGF\static-compile') `
        -DestinationRoot (Join-Path $script:preparedContentRoot 'Reports\StaticCompile') `
        -StagingRoot $script:preparedContentRoot `
        -Include {
            param($file)
            $file.LastWriteTimeUtc -ge $script:ciStartedUtc.AddSeconds(-2) -and
            $file.Name.EndsWith('.log', [StringComparison]::OrdinalIgnoreCase)
        }

    $sbpTarget = $script:sbpTargetDirectories[$script:target]
    foreach ($packageName in $script:packageNames) {
        Copy-TreeFiles `
            -SourceRoot (Join-Path `
                $script:resolvedProject `
                "Bundles\Stage3\SBP\$sbpTarget\$packageName\$PackageVersion") `
            -DestinationRoot (Join-Path `
                $script:preparedContentRoot `
                "Resources\SBP\$sbpTarget\$packageName\$PackageVersion") `
            -StagingRoot $script:preparedContentRoot
        Copy-TreeFiles `
            -SourceRoot (Join-Path `
                $script:resolvedProject `
                "Assets\StreamingAssets\yoo\$packageName") `
            -DestinationRoot (Join-Path `
                $script:preparedContentRoot `
                "Resources\Builtin\$packageName") `
            -StagingRoot $script:preparedContentRoot `
            -Include {
                param($file)
                -not $file.Name.EndsWith('.meta', [StringComparison]::OrdinalIgnoreCase)
            }
    }

    $fileRecords = @(Get-ChildItem -LiteralPath $script:preparedContentRoot -File -Recurse |
        Sort-Object FullName |
        ForEach-Object {
            [ordered]@{
                path = Get-SafeRelativePath `
                    -RootPath $script:preparedContentRoot `
                    -FullPath $_.FullName `
                    -Description 'Android 准备内容相对路径'
                bytes = [long]$_.Length
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).
                    Hash.ToLowerInvariant()
            }
        })
    if ($fileRecords.Count -lt 3) {
        throw 'Android 准备内容快照缺少两份 BuildManifest 或 CodePackage 源文件。'
    }

    [ordered]@{
        schemaVersion = 2
        profileId = $ProfileId
        packageVersion = $PackageVersion
        sbpTarget = $sbpTarget
        packageCount = $script:packageNames.Count
        buildNumber = $env:TGF_BUILD_NUMBER
        sourceRevision = $env:TGF_SOURCE_REVISION
        files = $fileRecords
    } | ConvertTo-Json -Depth 8 |
        Set-Content `
            -LiteralPath (Join-Path $script:preparedContentRoot 'prepared-content.json') `
            -Encoding utf8NoBOM

    Write-Output "[FRAMEWORK_ANDROID_PREPARED_CONTENT_READY] root=$($script:preparedContentRoot) files=$($fileRecords.Count)"
}

function Assert-PreparedReleaseAndroidContent {
    if ($ProfileId -cne 'release-android') {
        throw '准备内容快照复核只允许用于 release-android。'
    }
    if (-not (Test-Path -LiteralPath $script:preparedContentRoot -PathType Container)) {
        throw "Android 最终归档缺少准备内容快照：$($script:preparedContentRoot)。"
    }

    $descriptorPath = Join-Path $script:preparedContentRoot 'prepared-content.json'
    if (-not (Test-Path -LiteralPath $descriptorPath -PathType Leaf)) {
        throw "Android 准备内容快照缺少身份清单：$descriptorPath。"
    }

    try {
        $descriptor = Get-Content -LiteralPath $descriptorPath -Raw -Encoding UTF8 |
            ConvertFrom-Json -Depth 16
    }
    catch {
        throw "Android 准备内容快照身份清单无法解析：$($_.Exception.Message)"
    }

    if ([int]$descriptor.schemaVersion -ne 2 -or
        [string]$descriptor.profileId -cne 'release-android' -or
        [string]$descriptor.packageVersion -cne $PackageVersion -or
        [string]$descriptor.sbpTarget -cne 'Android' -or
        [int]$descriptor.packageCount -ne $script:packageNames.Count -or
        [string]$descriptor.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$descriptor.sourceRevision -cne $env:TGF_SOURCE_REVISION) {
        throw 'Android 准备内容快照的版本、构建号或源码身份不匹配。'
    }

    $records = @($descriptor.files)
    if ($records.Count -lt 3) {
        throw 'Android 准备内容快照身份清单没有完整记录文件。'
    }

    $recordedPaths = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::Ordinal)
    foreach ($record in $records) {
        $relativePath = [string]$record.path
        if ([string]::IsNullOrWhiteSpace($relativePath) -or
            [IO.Path]::IsPathRooted($relativePath) -or
            $relativePath -match '(^|[\\/])\.\.([\\/]|$)' -or
            -not $recordedPaths.Add($relativePath.Replace('\', '/')) -or
            [long]$record.bytes -le 0 -or
            [string]$record.sha256 -cnotmatch '^[0-9a-f]{64}$') {
            throw "Android 准备内容快照文件记录无效或重复：$relativePath。"
        }

        $filePath = Assert-PathInsideRoot `
            -CandidatePath (Join-Path $script:preparedContentRoot $relativePath) `
            -RootPath $script:preparedContentRoot `
            -Description 'Android 准备内容文件'
        if (-not (Test-Path -LiteralPath $filePath -PathType Leaf)) {
            throw "Android 准备内容文件缺失：$relativePath。"
        }

        $item = Get-Item -LiteralPath $filePath
        $actualSha256 = (Get-FileHash -LiteralPath $filePath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ([long]$item.Length -ne [long]$record.bytes -or
            $actualSha256 -cne [string]$record.sha256) {
            throw "Android 准备内容文件大小或摘要不匹配：$relativePath。"
        }
    }

    foreach ($requiredPath in @(
            'Manifests/BootstrapPackage/BuildManifest.json',
            'Manifests/StreamingAssets/BuildManifest.json')) {
        if (-not $recordedPaths.Contains($requiredPath)) {
            throw "Android 准备内容快照缺少必需清单：$requiredPath。"
        }
    }
    foreach ($packageName in $script:packageNames) {
        foreach ($requiredPath in @(
                "Resources/SBP/Android/$packageName/$PackageVersion/$packageName.version",
                "Resources/SBP/Android/$packageName/$PackageVersion/${packageName}_${PackageVersion}.json",
                "Resources/SBP/Android/$packageName/$PackageVersion/${packageName}_${PackageVersion}.bytes",
                "Resources/SBP/Android/$packageName/$PackageVersion/${packageName}_${PackageVersion}.hash",
                "Resources/Builtin/$packageName/BuildinCatalog.json",
                "Resources/Builtin/$packageName/BuildinCatalog.bytes",
                "Resources/Builtin/$packageName/$packageName.version",
                "Resources/Builtin/$packageName/${packageName}_${PackageVersion}.bytes",
                "Resources/Builtin/$packageName/${packageName}_${PackageVersion}.hash")) {
            if (-not $recordedPaths.Contains($requiredPath)) {
                throw "Android 准备内容快照缺少六包 SBP/Builtin 闭包文件：$requiredPath。"
            }
        }
    }
    if (-not @($records | Where-Object {
                ([string]$_.path).StartsWith(
                    'Resources/CodePackageSource/',
                    [StringComparison]::OrdinalIgnoreCase)
            })) {
        throw 'Android 准备内容快照没有 CodePackage 源文件。'
    }
    if (-not @($records | Where-Object {
                ([string]$_.path).StartsWith(
                    'Reports/StaticCompile/',
                    [StringComparison]::OrdinalIgnoreCase)
            })) {
        throw 'Android 准备内容快照没有本轮 TGF 静态编译日志。'
    }

    $actualPaths = @(Get-ChildItem -LiteralPath $script:preparedContentRoot -File -Recurse |
        Where-Object FullName -ne $descriptorPath |
        ForEach-Object {
            Get-SafeRelativePath `
                -RootPath $script:preparedContentRoot `
                -FullPath $_.FullName `
                -Description 'Android 准备内容复核相对路径'
        })
    $unexpectedPaths = @($actualPaths | Where-Object { -not $recordedPaths.Contains($_) })
    if ($actualPaths.Count -ne $records.Count -or $unexpectedPaths.Count -gt 0) {
        throw "Android 准备内容快照包含未登记文件：$($unexpectedPaths -join ', ')。"
    }

    Write-Host "[FRAMEWORK_ANDROID_PREPARED_CONTENT_VERIFIED] root=$($script:preparedContentRoot) files=$($records.Count)"
    return $script:preparedContentRoot
}

function Copy-RecentSmokeEvidence {
    param(
        [Parameter(Mandatory = $true)]
        [string]$DestinationRoot,

        [Parameter(Mandatory = $true)]
        [string]$StagingRoot
    )

    $sourceRoot = Join-Path $script:resolvedProject 'Logs\PlayerSmoke'
    if (-not (Test-Path -LiteralPath $sourceRoot -PathType Container)) {
        if ($script:RequirePlatformSmokeValue) {
            throw '完整平台冒烟未生成 PlayerSmoke 日志目录。'
        }

        return
    }

    $recentFiles = @(Get-ChildItem -LiteralPath $sourceRoot -File |
        Where-Object { $_.LastWriteTimeUtc -ge $script:smokeStartedUtc.AddSeconds(-2) })
    if ($script:RequirePlatformSmokeValue -and $recentFiles.Count -eq 0) {
        throw '完整平台冒烟未生成本轮新鲜日志。'
    }

    foreach ($file in $recentFiles) {
        Copy-RequiredFile `
            -SourcePath $file.FullName `
            -DestinationPath (Join-Path $DestinationRoot $file.Name) `
            -StagingRoot $StagingRoot
    }
}

function Clear-PlayerRuntimeOverrides {
    foreach ($name in $script:runtimeOverrideNames) {
        Remove-Item "Env:$name" -ErrorAction SilentlyContinue
    }
}

function Restore-PlayerRuntimeOverrides {
    foreach ($name in $script:runtimeOverrideNames) {
        $value = $script:runtimeOverrideSnapshot[$name]
        if ($null -eq $value) {
            Remove-Item "Env:$name" -ErrorAction SilentlyContinue
        }
        else {
            [Environment]::SetEnvironmentVariable(
                $name,
                [string]$value,
                [EnvironmentVariableTarget]::Process)
        }
    }
}

function Write-TrackedFileTransactionAudit {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Transaction,

        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [object[]]$ChangesBeforeRestore,

        [Parameter(Mandatory = $true)]
        [bool]$Restored,

        [AllowEmptyString()]
        [string]$RestorationError = ''
    )

    $watchedDefinitions = @(
        [ordered]@{
            name = 'BuildManifest'
            path = 'Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json；Assets/StreamingAssets/tgf/BuildManifest.json'
            matcher = {
                param($path)
                $path -ceq 'Assets/Game/Content/BootstrapPackage/Build/BuildManifest.json' -or
                    $path -ceq 'Assets/StreamingAssets/tgf/BuildManifest.json'
            }
        },
        [ordered]@{
            name = 'HybridCLRGenerate'
            path = 'Assets/HybridCLRGenerate/'
            matcher = { param($path) $path.StartsWith('Assets/HybridCLRGenerate/', [StringComparison]::OrdinalIgnoreCase) }
        },
        [ordered]@{
            name = 'CodePackage'
            path = 'Assets/Game/Content/CodePackage/'
            matcher = { param($path) $path.StartsWith('Assets/Game/Content/CodePackage/', [StringComparison]::OrdinalIgnoreCase) }
        },
        [ordered]@{
            name = 'BuildProfiles'
            path = 'Assets/Settings/Build Profiles/'
            matcher = { param($path) $path.StartsWith('Assets/Settings/Build Profiles/', [StringComparison]::OrdinalIgnoreCase) }
        },
        [ordered]@{
            name = 'ProjectSettings'
            path = 'ProjectSettings/'
            matcher = { param($path) $path.StartsWith('ProjectSettings/', [StringComparison]::OrdinalIgnoreCase) }
        }
    )
    $watchedAreas = @($watchedDefinitions | ForEach-Object {
            $definition = $_
            $areaChanges = @($ChangesBeforeRestore | Where-Object {
                    & $definition.matcher ([string]$_.path)
                })
            [ordered]@{
                name = $definition.name
                path = $definition.path
                changedFileCount = $areaChanges.Count
                changedFiles = @($areaChanges | ForEach-Object { $_.path })
            }
        })

    $workspaceStatus = @(Get-FrameworkGitStatus `
            -ProjectRoot $script:resolvedProject `
            -UntrackedFiles all `
            -ExcludedRelativePaths $script:frozenGitStatusExcludedRelativePaths)

    $reportRoot = Join-Path $script:resolvedProject 'Artifacts\BuildReports'
    New-Item -ItemType Directory -Path $reportRoot -Force | Out-Null
    $reportPath = Join-Path $reportRoot "tracked-file-transaction-$ProfileId.json"
    [ordered]@{
        schemaVersion = 1
        profileId = $ProfileId
        packageVersion = $PackageVersion
        buildNumber = $env:TGF_BUILD_NUMBER
        sourceRevision = $env:TGF_SOURCE_REVISION
        workspaceInitiallyClean = $script:workspaceInitiallyClean
        trackedFileCount = @($Transaction.entries).Count
        changedFileCountBeforeRestore = $ChangesBeforeRestore.Count
        changedFilesBeforeRestore = @($ChangesBeforeRestore | ForEach-Object {
                [ordered]@{
                    path = $_.path
                    kind = $_.kind
                    beforeBytes = $_.beforeBytes
                    beforeSha256 = $_.beforeSha256
                    afterBytes = $_.afterBytes
                    afterSha256 = $_.afterSha256
                }
            })
        watchedAreas = $watchedAreas
        restored = $Restored
        restorationError = if ([string]::IsNullOrWhiteSpace($RestorationError)) {
            $null
        }
        else {
            $RestorationError
        }
        workspaceStatusAfterRestore = $workspaceStatus
        generatedUtc = [DateTime]::UtcNow.ToString('O')
    } | ConvertTo-Json -Depth 10 |
        Set-Content -LiteralPath $reportPath -Encoding utf8NoBOM

    Write-Output "[FRAMEWORK_TRACKED_TRANSACTION_AUDIT_READY] restored=$Restored report=$reportPath"
}

function Get-FrameworkCertificateSha256 {
    param(
        [Parameter(Mandatory = $true)]
        [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate
    )

    if ($null -eq $Certificate.RawData -or $Certificate.RawData.Length -le 0) {
        throw 'Windows Authenticode 证书没有可复核的原始数据。'
    }

    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return [Convert]::ToHexString($sha256.ComputeHash($Certificate.RawData)).
            ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
}

function Get-WindowsImmutableLayoutEvidence {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ResolvedPlayerPath
    )

    $playerDirectory = Split-Path -Parent $ResolvedPlayerPath
    $layoutItems = @(Get-ChildItem -LiteralPath $playerDirectory -Recurse -Force)
    $reparseItems = @($layoutItems | Where-Object {
            ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0
        })
    if ($reparseItems.Count -gt 0) {
        throw "Windows 正式归档的 Player/Data 包含重解析点：$($reparseItems[0].FullName)。"
    }

    $files = @($layoutItems |
        Where-Object {
            $_ -is [IO.FileInfo] -and
            -not [string]::Equals(
                $_.FullName,
                $ResolvedPlayerPath,
                [StringComparison]::OrdinalIgnoreCase)
        } |
        Sort-Object FullName |
        ForEach-Object {
            [pscustomobject]@{
                RelativePath = Get-SafeRelativePath `
                    -RootPath $playerDirectory `
                    -FullPath $_.FullName `
                    -Description 'Windows Player 不可变文件相对路径'
                Bytes = [long]$_.Length
                Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).
                    Hash.ToLowerInvariant()
            }
        })
    if ($files.Count -le 0) {
        throw 'Windows 正式归档的 Player/Data 不可变文件集合为空。'
    }

    $canonicalText = ($files | Sort-Object RelativePath | ForEach-Object {
            "$($_.RelativePath)`0$($_.Bytes)`0$($_.Sha256)"
        }) -join "`n"
    $canonicalBytes = [Text.UTF8Encoding]::new($false).GetBytes($canonicalText)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        $layoutSha256 = [Convert]::ToHexString($sha256.ComputeHash($canonicalBytes)).
            ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }

    return [pscustomobject]@{
        FileCount = $files.Count
        Sha256 = $layoutSha256
    }
}

function Assert-WindowsAuthenticodeReport {
    $reportPath = Join-Path `
        $script:resolvedProject `
        'Artifacts\BuildReports\release-windows-authenticode.json'
    if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf)) {
        throw "Windows 正式归档缺少 Authenticode 复核报告：$reportPath。"
    }
    $reportItem = Get-Item -LiteralPath $reportPath
    if ($reportItem.Length -le 0 -or
        $reportItem.LastWriteTimeUtc -lt $script:ciStartedUtc.AddSeconds(-2)) {
        throw 'Windows Authenticode 复核报告为空或不是本轮新鲜证据。'
    }

    $report = Get-Content -LiteralPath $reportPath -Raw -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    $playerPath = Join-Path `
        $script:resolvedProject `
        'Builds\Release\Windows\TGFFramework.exe'
    if (-not (Test-Path -LiteralPath $playerPath -PathType Leaf)) {
        throw "Windows 正式归档缺少签名 Player：$playerPath。"
    }
    $resolvedPlayerPath = (Resolve-Path -LiteralPath $playerPath).Path
    $expectedCertificateSha256 = ($env:TGF_WINDOWS_CERTIFICATE_SHA256 -replace '[:\s]', '').
        ToLowerInvariant()
    $expectedTimestampUrl = ([Uri]$env:TGF_WINDOWS_TIMESTAMP_URL).AbsoluteUri
    $actualFileSha256 = (Get-FileHash -LiteralPath $resolvedPlayerPath -Algorithm SHA256).
        Hash.ToLowerInvariant()
    $actualLayout = Get-WindowsImmutableLayoutEvidence -ResolvedPlayerPath $resolvedPlayerPath

    if (-not $IsWindows) {
        throw 'Windows Authenticode 最终复核只能在 Windows Runner 上执行。'
    }
    $signatureCommand = Get-Command `
        -Name 'Get-AuthenticodeSignature' `
        -CommandType Cmdlet `
        -ErrorAction SilentlyContinue
    if ($null -eq $signatureCommand) {
        throw 'Windows 正式归档前缺少 Get-AuthenticodeSignature，无法重新复核当前 Player。'
    }
    $signatures = @(Get-AuthenticodeSignature -LiteralPath $resolvedPlayerPath -ErrorAction Stop)
    if ($signatures.Count -ne 1) {
        throw "Windows 正式归档前必须取得唯一签名结果，实际数量为 $($signatures.Count)。"
    }
    $signature = $signatures[0]
    if ([string]$signature.Status -cne 'Valid' -or
        [string]$signature.SignatureType -cne 'Authenticode' -or
        $null -eq $signature.SignerCertificate -or
        $null -eq $signature.TimeStamperCertificate) {
        throw 'Windows 正式归档前的当前 Player 不具备 Valid Authenticode 与时间戳证书。'
    }
    $actualSignerCertificateSha256 = Get-FrameworkCertificateSha256 `
        -Certificate $signature.SignerCertificate
    $actualTimestampCertificateSha256 = Get-FrameworkCertificateSha256 `
        -Certificate $signature.TimeStamperCertificate

    $embeddedManifestPath = Join-Path `
        (Split-Path -Parent $resolvedPlayerPath) `
        'TGFFramework_Data\StreamingAssets\tgf\BuildManifest.json'
    if (-not (Test-Path -LiteralPath $embeddedManifestPath -PathType Leaf)) {
        throw "Windows 正式归档缺少内嵌 BuildManifest：$embeddedManifestPath。"
    }
    $embeddedManifest = Get-Content -LiteralPath $embeddedManifestPath -Raw -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    $buildReportPath = Join-Path `
        $script:resolvedProject `
        'Artifacts\BuildReports\release-windows.json'
    if (-not (Test-Path -LiteralPath $buildReportPath -PathType Leaf)) {
        throw "Windows 正式归档缺少 Player BuildReport：$buildReportPath。"
    }
    $buildReport = Get-Content -LiteralPath $buildReportPath -Raw -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    $verifiedAtUtc = [DateTimeOffset]::MinValue
    $verifiedAtValid = [DateTimeOffset]::TryParse(
        [string]$report.verifiedAtUtc,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal,
        [ref]$verifiedAtUtc)
    if ([int]$report.schemaVersion -ne 1 -or
        [string]$report.profileId -cne 'release-windows' -or
        [string]$report.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$report.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$report.playerPath -cne $resolvedPlayerPath -or
        [string]$report.fileSha256 -cne $actualFileSha256 -or
        [int]$report.immutableLayoutFileCount -ne [int]$actualLayout.FileCount -or
        [string]$report.immutableLayoutSha256 -cne [string]$actualLayout.Sha256 -or
        [string]$report.cert.sha256 -cne $expectedCertificateSha256 -or
        [string]$report.cert.sha256 -cne $actualSignerCertificateSha256 -or
        [string]$report.cert.subject -cne [string]$signature.SignerCertificate.Subject -or
        [string]$report.cert.issuer -cne [string]$signature.SignerCertificate.Issuer -or
        [string]$report.cert.serialNumber -cne [string]$signature.SignerCertificate.SerialNumber -or
        [string]$report.timestamp.url -cne $expectedTimestampUrl -or
        [string]$report.timestamp.certificateSha256 -cne $actualTimestampCertificateSha256 -or
        [string]$report.timestamp.subject -cne [string]$signature.TimeStamperCertificate.Subject -or
        [string]$report.timestamp.issuer -cne [string]$signature.TimeStamperCertificate.Issuer -or
        [string]$report.timestamp.serialNumber -cne [string]$signature.TimeStamperCertificate.SerialNumber -or
        [string]$embeddedManifest.profileId -cne 'release-windows' -or
        [string]$embeddedManifest.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$embeddedManifest.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$buildReport.profileId -cne 'release-windows' -or
        [string]$buildReport.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$buildReport.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$buildReport.manifestSha256 -cne [string]$embeddedManifest.manifestSha256 -or
        [string]$buildReport.result -cne 'Succeeded' -or
        [string]$buildReport.actualPlatform -cne 'StandaloneWindows64' -or
        [string]$buildReport.actualOutputPath -cne $resolvedPlayerPath -or
        $buildReport.platformMatches -isnot [bool] -or
        -not [bool]$buildReport.platformMatches -or
        $buildReport.outputPathMatches -isnot [bool] -or
        -not [bool]$buildReport.outputPathMatches -or
        $buildReport.connectWithProfiler -isnot [bool] -or
        [bool]$buildReport.connectWithProfiler -or
        $buildReport.connectWithProfilerRequested -isnot [bool] -or
        [bool]$buildReport.connectWithProfilerRequested -or
        $buildReport.externalSigningRequired -isnot [bool] -or
        -not [bool]$buildReport.externalSigningRequired -or
        -not $verifiedAtValid -or
        $verifiedAtUtc.UtcDateTime -lt $script:ciStartedUtc.AddSeconds(-2) -or
        $verifiedAtUtc.UtcDateTime -gt [DateTime]::UtcNow.AddMinutes(5)) {
        throw 'Windows 当前 Player、BuildManifest、BuildReport、Authenticode、时间戳或不可变布局复核不匹配。'
    }

    Write-Host "[FRAMEWORK_WINDOWS_AUTHENTICODE_REPORT_READY] report=$reportPath"
    return $reportPath
}

function New-FrameworkArchive {
    $buildNumber = $env:TGF_BUILD_NUMBER
    $preparedContentRoot = $null
    if ($ArchiveExistingBuild -and $ProfileId -eq 'release-android') {
        $preparedContentRoot = Assert-PreparedReleaseAndroidContent
        if ([string]::IsNullOrWhiteSpace([string]$preparedContentRoot)) {
            throw 'Android 最终归档未取得经过复核的准备内容目录。'
        }
    }
    $archiveRoot = Assert-PathInsideRoot `
        -CandidatePath (Join-Path $script:resolvedProject "Artifacts\Archives\$buildNumber") `
        -RootPath $script:resolvedProject `
        -Description '发布归档目录'
    $archivePath = Assert-PathInsideRoot `
        -CandidatePath (Join-Path $archiveRoot "$ProfileId.zip") `
        -RootPath $archiveRoot `
        -Description '发布归档文件'
    $stagingRoot = Assert-PathInsideRoot `
        -CandidatePath (Join-Path $script:resolvedProject "Artifacts\ReleaseStaging\$buildNumber\$ProfileId") `
        -RootPath $script:resolvedProject `
        -Description '发布暂存目录'
    if (Test-Path -LiteralPath $stagingRoot) {
        throw "发布暂存目录已存在，为避免混入旧产物而拒绝覆盖：$stagingRoot。"
    }

    if (Test-Path -LiteralPath $archivePath) {
        throw "发布归档已存在，为避免覆盖历史证据而拒绝继续：$archivePath。"
    }

    New-Item -ItemType Directory -Path $archiveRoot -Force | Out-Null
    New-Item -ItemType Directory -Path $stagingRoot -Force | Out-Null

    $playerSource = Join-Path $script:resolvedProject $script:playerArchiveRoots[$ProfileId]
    Copy-TreeFiles `
        -SourceRoot $playerSource `
        -DestinationRoot (Join-Path $stagingRoot 'Player') `
        -StagingRoot $stagingRoot

    $packageNames = @($script:packageNames)
    $builtinCatalogRelativePaths = [Collections.Generic.List[string]]::new()
    $sbpTarget = $script:sbpTargetDirectories[$script:target]
    foreach ($packageName in $packageNames) {
        $packageVersionRoot = if ($null -ne $preparedContentRoot) {
            Join-Path `
                $preparedContentRoot `
                "Resources\SBP\$sbpTarget\$packageName\$PackageVersion"
        }
        else {
            Join-Path `
                $script:resolvedProject `
                "Bundles\Stage3\SBP\$sbpTarget\$packageName\$PackageVersion"
        }
        Copy-TreeFiles `
            -SourceRoot $packageVersionRoot `
            -DestinationRoot (Join-Path `
                $stagingRoot `
                "Resources\SBP\$sbpTarget\$packageName\$PackageVersion") `
            -StagingRoot $stagingRoot

        $builtinRoot = if ($null -ne $preparedContentRoot) {
            Join-Path $preparedContentRoot "Resources\Builtin\$packageName"
        }
        else {
            Join-Path $script:resolvedProject "Assets\StreamingAssets\yoo\$packageName"
        }
        $builtinDestination = Join-Path $stagingRoot "Resources\Builtin\$packageName"
        foreach ($manifestName in @(
                'BuildinCatalog.json',
                'BuildinCatalog.bytes',
                "${packageName}_${PackageVersion}.bytes",
                "${packageName}_${PackageVersion}.hash",
                "$packageName.version")) {
            Copy-RequiredFile `
                -SourcePath (Join-Path $builtinRoot $manifestName) `
                -DestinationPath (Join-Path $builtinDestination $manifestName) `
                -StagingRoot $stagingRoot
        }
        foreach ($catalogName in @('BuildinCatalog.json', 'BuildinCatalog.bytes')) {
            $builtinCatalogRelativePaths.Add(
                "Resources/Builtin/$packageName/$catalogName")
        }

        $versionText = [IO.File]::ReadAllText(
            (Join-Path $builtinRoot "$packageName.version"),
            [Text.Encoding]::UTF8)
        if ($versionText -cne $PackageVersion) {
            throw "Builtin 包 $packageName 的版本为 $versionText，期望 $PackageVersion。"
        }

        $manifestNames = @(
            "${packageName}_${PackageVersion}.bytes",
            "${packageName}_${PackageVersion}.hash",
            "${packageName}_${PackageVersion}.json",
            "$packageName.version"
        )
        $packageFiles = @(Get-ChildItem -LiteralPath $packageVersionRoot -File |
            Where-Object { $_.Name -notin $manifestNames })
        foreach ($packageFile in $packageFiles) {
            $builtinFile = Join-Path $builtinRoot $packageFile.Name
            if (Test-Path -LiteralPath $builtinFile -PathType Leaf) {
                Copy-RequiredFile `
                    -SourcePath $builtinFile `
                    -DestinationPath (Join-Path $builtinDestination $packageFile.Name) `
                    -StagingRoot $stagingRoot
            }
        }
    }

    $codePackageSourceRoot = if ($null -ne $preparedContentRoot) {
        Join-Path $preparedContentRoot 'Resources\CodePackageSource'
    }
    else {
        Join-Path $script:resolvedProject 'Assets\Game\Content\CodePackage'
    }
    Copy-TreeFiles `
        -SourceRoot $codePackageSourceRoot `
        -DestinationRoot (Join-Path $stagingRoot 'Resources\CodePackageSource') `
        -StagingRoot $stagingRoot `
        -Include { param($file) -not $file.Name.EndsWith('.meta', [StringComparison]::OrdinalIgnoreCase) }

    $bootstrapManifestSource = if ($null -ne $preparedContentRoot) {
        Join-Path $preparedContentRoot 'Manifests\BootstrapPackage\BuildManifest.json'
    }
    else {
        Join-Path $script:resolvedProject 'Assets\Game\Content\BootstrapPackage\Build\BuildManifest.json'
    }
    $streamingManifestSource = if ($null -ne $preparedContentRoot) {
        Join-Path $preparedContentRoot 'Manifests\StreamingAssets\BuildManifest.json'
    }
    else {
        Join-Path $script:resolvedProject 'Assets\StreamingAssets\tgf\BuildManifest.json'
    }
    $requiredFiles = @(
        @(
            $bootstrapManifestSource,
            'Manifests\BootstrapPackage\BuildManifest.json'),
        @(
            $streamingManifestSource,
            'Manifests\StreamingAssets\BuildManifest.json'),
        @(
            "Artifacts\BuildReports\$ProfileId.json",
            "Reports\Build\$ProfileId.json"),
        @(
            "Artifacts\BuildReports\release-compatibility-$ProfileId.json",
            "Reports\Build\release-compatibility-$ProfileId.json"),
        @(
            'Artifacts\TestResults\editmode.xml',
            'Reports\Tests\editmode.xml'),
        @(
            'Artifacts\TestResults\playmode.xml',
            'Reports\Tests\playmode.xml'),
        @(
            'Logs\CI\stage3-project-generation.log',
            'Logs\CI\stage3-project-generation.log'),
        @(
            'Logs\CI\stage4-generation.log',
            'Logs\CI\stage4-generation.log'),
        @(
            'Logs\CI\stage5-generation.log',
            'Logs\CI\stage5-generation.log'),
        @(
            'Logs\CI\stage9-profile-generation.log',
            'Logs\CI\stage9-profile-generation.log'),
        @(
            'Logs\CI\stage4-static.log',
            'Logs\CI\stage4-static.log'),
        @(
            'Logs\CI\stage5-static.log',
            'Logs\CI\stage5-static.log'),
        @(
            'Logs\CI\stage7-static.log',
            'Logs\CI\stage7-static.log'),
        @(
            'Logs\CI\stage9-static.log',
            'Logs\CI\stage9-static.log'),
        @(
            'Logs\CI\architecture-dependency-scan.log',
            'Logs\CI\architecture-dependency-scan.log'),
        @(
            'Logs\CI\build-manifest.log',
            'Logs\CI\build-manifest.log'),
        @(
            'Logs\CI\release-compatibility.log',
            'Logs\CI\release-compatibility.log'),
        @(
            "Logs\Stage3Validation\yooasset-EditorSimulate-$($script:target).log",
            "Logs\Stage3Validation\yooasset-EditorSimulate-$($script:target).log"),
        @(
            "Logs\Stage3Validation\hybridclr-$($script:target).log",
            "Logs\Stage3Validation\hybridclr-$($script:target).log"),
        @(
            "Logs\Stage3Validation\yooasset-SBP-$($script:target).log",
            "Logs\Stage3Validation\yooasset-SBP-$($script:target).log"),
        @(
            "Logs\Build\$ProfileId.log",
            "Logs\Build\$ProfileId.log"),
        @(
            "Logs\Build\compatibility-$ProfileId.log",
            "Logs\Build\compatibility-$ProfileId.log")
    )
    foreach ($entry in $requiredFiles) {
        $sourcePath = if ([IO.Path]::IsPathRooted([string]$entry[0])) {
            [string]$entry[0]
        }
        else {
            Join-Path $script:resolvedProject ([string]$entry[0])
        }
        Copy-RequiredFile `
            -SourcePath $sourcePath `
            -DestinationPath (Join-Path $stagingRoot $entry[1]) `
            -StagingRoot $stagingRoot
    }

    if ($ProfileId -eq 'release-android') {
        foreach ($androidReportName in @(
                'release-android-aab-verification.json',
                'release-android-aab-jarsigner.log')) {
            Copy-RequiredFile `
                -SourcePath (Join-Path $script:resolvedProject "Artifacts\BuildReports\$androidReportName") `
                -DestinationPath (Join-Path $stagingRoot "Reports\Build\$androidReportName") `
                -StagingRoot $stagingRoot
        }

        $androidDeviceEvidenceRoot = Assert-ReleaseAndroidDeviceEvidence
        Copy-TreeFiles `
            -SourceRoot $androidDeviceEvidenceRoot `
            -DestinationRoot (Join-Path $stagingRoot 'DeviceEvidence\Android') `
            -StagingRoot $stagingRoot
        Copy-RequiredFile `
            -SourcePath (Join-Path $androidDeviceEvidenceRoot 'player-smoke.log') `
            -DestinationPath (Join-Path $stagingRoot 'Logs\PlayerSmoke\release-android-device.log') `
            -StagingRoot $stagingRoot

        if ($null -ne $preparedContentRoot) {
            Copy-RequiredFile `
                -SourcePath (Join-Path $preparedContentRoot 'prepared-content.json') `
                -DestinationPath (Join-Path $stagingRoot 'Reports\Build\prepared-content.json') `
                -StagingRoot $stagingRoot
            Copy-RequiredFile `
                -SourcePath (Join-Path `
                    $script:resolvedProject `
                    'Artifacts\BuildReports\tracked-file-transaction-release-android.json') `
                -DestinationPath (Join-Path `
                    $stagingRoot `
                    'Reports\Build\tracked-file-transaction-release-android.json') `
                -StagingRoot $stagingRoot
        }
    }

    if ($ProfileId -eq 'release-windows') {
        $authenticodeReportPath = Assert-WindowsAuthenticodeReport
        Copy-RequiredFile `
            -SourcePath $authenticodeReportPath `
            -DestinationPath (Join-Path $stagingRoot 'Reports\Build\release-windows-authenticode.json') `
            -StagingRoot $stagingRoot
    }

    if ($null -ne $preparedContentRoot) {
        Copy-TreeFiles `
            -SourceRoot (Join-Path $preparedContentRoot 'Reports\StaticCompile') `
            -DestinationRoot (Join-Path $stagingRoot 'Logs\CI\TGF\static-compile') `
            -StagingRoot $stagingRoot `
            -Include {
                param($file)
                $file.Name.EndsWith('.log', [StringComparison]::OrdinalIgnoreCase)
            }
    }
    else {
        Copy-TreeFiles `
            -SourceRoot (Join-Path $script:resolvedProject 'Logs\CI\TGF\static-compile') `
            -DestinationRoot (Join-Path $stagingRoot 'Logs\CI\TGF\static-compile') `
            -StagingRoot $stagingRoot `
            -Include {
                param($file)
                $file.LastWriteTimeUtc -ge $script:ciStartedUtc.AddSeconds(-2) -and
                $file.Name.EndsWith('.log', [StringComparison]::OrdinalIgnoreCase)
            }
    }

    if ($RunNetworkIntegration) {
        Copy-RequiredFile `
            -SourcePath (Join-Path $script:resolvedProject 'Artifacts\TestResults\stage6-tgf-unity-integration.xml') `
            -DestinationPath (Join-Path $stagingRoot 'Reports\Tests\stage6-tgf-unity-integration.xml') `
            -StagingRoot $stagingRoot
        Copy-TreeFiles `
            -SourceRoot (Join-Path $script:resolvedProject 'Logs\CI\TGF') `
            -DestinationRoot (Join-Path $stagingRoot 'Logs\CI\TGF') `
            -StagingRoot $stagingRoot `
            -Include {
                param($file)
                $file.LastWriteTimeUtc -ge $script:ciStartedUtc.AddSeconds(-2) -and
                $file.DirectoryName.TrimEnd('\') -eq
                    (Join-Path $script:resolvedProject 'Logs\CI\TGF').TrimEnd('\') -and
                $file.Name -like 'stage6-tgf-*.log'
            }
    }

    if ($ProfileId -ne 'release-android') {
        Copy-RecentSmokeEvidence `
            -DestinationRoot (Join-Path $stagingRoot 'Logs\PlayerSmoke') `
            -StagingRoot $stagingRoot
    }

    if ($ProfileId -eq 'development-windows') {
        if ([string]::IsNullOrWhiteSpace([string]$script:stage7EvidenceRoot)) {
            throw 'development-windows 最终归档缺少本轮 Stage7 Windows Player 性能证据目录。'
        }
        if ([string]::IsNullOrWhiteSpace([string]$script:stage7EditorEvidencePath)) {
            throw 'development-windows 最终归档缺少本轮 Stage7 Editor 基准证据。'
        }

        Copy-TreeFiles `
            -SourceRoot $script:stage7EvidenceRoot `
            -DestinationRoot (Join-Path $stagingRoot 'Performance\Stage7\Windows') `
            -StagingRoot $stagingRoot
        foreach ($editorEvidenceEntry in @(
                @($script:stage7EditorEvidencePath, 'Performance\Stage7\Editor\performance-evidence.json'),
                @('Logs\Stage7\benchmark-report.json', 'Performance\Stage7\Editor\benchmark-report.json'),
                @('Logs\Stage7\benchmark-unity.log', 'Performance\Stage7\Editor\benchmark-unity.log'),
                @('Logs\CI\stage7-editor-benchmark.log', 'Performance\Stage7\Editor\stage7-editor-benchmark.log'),
                @('Logs\CI\stage7-windows-player-capture.log', 'Performance\Stage7\Windows\stage7-windows-player-capture.log'))) {
            $editorEvidenceSource = if ([IO.Path]::IsPathRooted([string]$editorEvidenceEntry[0])) {
                [string]$editorEvidenceEntry[0]
            }
            else {
                Join-Path $script:resolvedProject ([string]$editorEvidenceEntry[0])
            }
            Copy-RequiredFile `
                -SourcePath $editorEvidenceSource `
                -DestinationPath (Join-Path $stagingRoot ([string]$editorEvidenceEntry[1])) `
                -StagingRoot $stagingRoot
        }
    }

    $fileRecords = @(Get-ChildItem -LiteralPath $stagingRoot -File -Recurse |
        Sort-Object FullName |
        ForEach-Object {
            [ordered]@{
                path = Get-SafeRelativePath `
                    -RootPath $stagingRoot `
                    -FullPath $_.FullName `
                    -Description '发布归档清单相对路径'
                bytes = $_.Length
                sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
            }
        })
    if ($fileRecords.Count -eq 0) {
        throw '发布暂存目录为空，拒绝生成归档。'
    }
    if ($builtinCatalogRelativePaths.Count -ne $packageNames.Count * 2) {
        throw '发布归档的六包 BuildinCatalog 期望集合数量不正确。'
    }
    $archivedPaths = @($fileRecords | ForEach-Object { [string]$_.path })
    foreach ($catalogRelativePath in $builtinCatalogRelativePaths) {
        if ($archivedPaths -cnotcontains $catalogRelativePath) {
            throw "发布归档缺少已验证的 Builtin Catalog：$catalogRelativePath。"
        }
    }

    $archiveManifest = [ordered]@{
        schemaVersion = 2
        profileId = $ProfileId
        target = $script:target
        packageVersion = $PackageVersion
        buildNumber = $buildNumber
        sourceRevision = $env:TGF_SOURCE_REVISION
        builtinCatalogCount = $builtinCatalogRelativePaths.Count
        files = $fileRecords
    } | ConvertTo-Json -Depth 6
    Set-Content `
        -LiteralPath (Join-Path $stagingRoot 'archive-manifest.json') `
        -Value $archiveManifest `
        -Encoding utf8NoBOM

    Compress-Archive `
        -Path (Join-Path $stagingRoot '*') `
        -DestinationPath $archivePath `
        -CompressionLevel Optimal
    $archiveHash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $script:archiveCompleted = $true
    Write-Output "[FRAMEWORK_CI_ARCHIVE_READY] path=$archivePath sha256=$archiveHash"
}

if ($SkipPlayerBuild -and -not $SkipArchive) {
    throw '-SkipPlayerBuild 必须同时传入 -SkipArchive；内容准备不能伪装成 Player 发布归档。'
}

if ($ArchiveExistingBuild -and ($SkipPlayerBuild -or $SkipArchive)) {
    throw '-ArchiveExistingBuild 不能与 -SkipPlayerBuild 或 -SkipArchive 同时使用。'
}

if ($ArchiveExistingBuild -and $ProfileId -ne 'release-android') {
    throw '-ArchiveExistingBuild 当前只允许在 release-android 外部设备门禁完成后使用。'
}

if ($ProfileId -eq 'release-android' -and -not $ArchiveExistingBuild -and -not $SkipArchive) {
    throw 'release-android 必须先以 -SkipArchive 构建并完成 APKS/物理设备门禁，再用 -ArchiveExistingBuild 生成最终归档。'
}

if ($ProfileId -eq 'development-android' -and $RequirePlatformSmoke -and -not $CleanAndroidInstall) {
    throw 'development-android 物理设备完整门禁必须显式传入 -CleanAndroidInstall，禁止复用旧安装和旧数据。'
}

if ($RunStage7WindowsPlayerCapture -and $ProfileId -ne 'development-windows') {
    throw '-RunStage7WindowsPlayerCapture 只允许用于 development-windows。'
}

if ($RunStage7WindowsPlayerCapture -and [string]$env:TGF_CONNECT_PROFILER -cne '1') {
    throw '-RunStage7WindowsPlayerCapture 要求在 Player 构建前显式设置 TGF_CONNECT_PROFILER=1。'
}

if ($RunStage3SamePlayerDemo -and $ProfileId -ne 'development-windows') {
    throw '-RunStage3SamePlayerDemo 只允许用于 development-windows。'
}

if ($RunStage3SamePlayerDemo -and ($SkipPlayerBuild -or $SkipArchive -or $ArchiveExistingBuild)) {
    throw '-RunStage3SamePlayerDemo 要求先完成标准 Player、平台冒烟和标准归档，不能跳过或复用构建。'
}

if ($RunStage3SamePlayerDemo -and -not $RunStage7WindowsPlayerCapture) {
    throw '-RunStage3SamePlayerDemo 要求同一轮先完成 Stage7 Windows Player 采集。'
}

$script:resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path.TrimEnd('\')
$projectVersionPath = Join-Path $script:resolvedProject 'ProjectSettings\ProjectVersion.txt'
if (-not (Test-Path -LiteralPath $projectVersionPath -PathType Leaf)) {
    throw "项目路径无效，缺少 ProjectVersion.txt：$script:resolvedProject。"
}

$gitRoot = (& git -C $script:resolvedProject rev-parse --show-toplevel).Trim()
if ($LASTEXITCODE -ne 0 -or [string]::IsNullOrWhiteSpace($gitRoot)) {
    throw '无法取得 Git 仓库根目录。'
}

$resolvedGitRoot = (Resolve-Path -LiteralPath $gitRoot).Path.TrimEnd('\')
if (-not [string]::Equals(
        $script:resolvedProject,
        $resolvedGitRoot,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw "ProjectPath 必须精确指向 Git 仓库根目录：$resolvedGitRoot。"
}

$script:logRoot = Assert-PathInsideRoot `
    -CandidatePath (Join-Path $script:resolvedProject 'Logs\CI') `
    -RootPath $script:resolvedProject `
    -Description 'CI 日志目录'
$script:testRoot = Assert-PathInsideRoot `
    -CandidatePath (Join-Path $script:resolvedProject 'Artifacts\TestResults') `
    -RootPath $script:resolvedProject `
    -Description '测试结果目录'
New-Item -ItemType Directory -Path $script:logRoot -Force | Out-Null
New-Item -ItemType Directory -Path $script:testRoot -Force | Out-Null

$cliVersion = (& unity --version).Trim()
if ($LASTEXITCODE -ne 0 -or $cliVersion -ne '1.0.0-beta.6') {
    throw "CI 要求 Unity CLI 1.0.0-beta.6，当前结果为：$cliVersion。"
}

$projectInfoText = & unity projects info $script:resolvedProject --non-interactive --format json
if ($LASTEXITCODE -ne 0) {
    throw 'Unity CLI 无法读取项目元数据。'
}

$projectInfo = $projectInfoText | ConvertFrom-Json
if (-not $projectInfo.success -or $projectInfo.data.version -ne '6000.5.10f1') {
    throw '项目必须锁定 Unity 6000.5.10f1。'
}

$script:workspaceInitiallyClean = Test-CleanWorkspace
if (-not $AllowDirtyWorkspace -and -not $script:workspaceInitiallyClean) {
    throw 'CI 必须从干净工作区开始；本地调试可显式传入 -AllowDirtyWorkspace。'
}

$profileTargets = @{
    'development-windows' = 'Windows'
    'release-windows' = 'Windows'
    'development-android' = 'Android'
    'release-android' = 'Android'
    'release-ios' = 'iOS'
    'webgl-minigame' = 'WebGL'
}
$script:target = $profileTargets[$ProfileId]
$script:sbpTargetDirectories = @{
    Windows = 'StandaloneWindows64'
    Android = 'Android'
    iOS = 'iOS'
    WebGL = 'WebGL'
}
$script:packageNames = @(
    'BootstrapPackage',
    'CodePackage',
    'ConfigPackage',
    'LocalizationPackage',
    'ContentPackage',
    'PlatformPackage'
)
$script:playerArchiveRoots = @{
    'development-windows' = 'Builds\Development\Windows'
    'release-windows' = 'Builds\Release\Windows'
    'development-android' = 'Builds\Development\Android'
    'release-android' = 'Builds\Release\Android'
    'release-ios' = 'Builds\Release\iOS'
    'webgl-minigame' = 'Builds\Release\WebGL'
}
$script:runtimeOverrideNames = @(
    'TGF_RESOURCE_PRIMARY_URL',
    'TGF_RESOURCE_FALLBACK_URL',
    'TGF_SERVER_ENDPOINT'
)
$script:runtimeOverrideSnapshot = @{}
foreach ($name in $script:runtimeOverrideNames) {
    $script:runtimeOverrideSnapshot[$name] = [Environment]::GetEnvironmentVariable(
        $name,
        [EnvironmentVariableTarget]::Process)
}
$script:RequirePlatformSmokeValue = [bool]$RequirePlatformSmoke
$script:smokeStartedUtc = [DateTime]::MaxValue
$script:ciStartedUtc = [DateTime]::UtcNow
$script:playerBuildCompleted = $false
$script:platformSmokeCompleted = $false
$script:archiveCompleted = $false
$script:stage7CaptureCompleted = $false
$script:stage3SamePlayerDemoCompleted = $false
$script:externalSigningCompleted = $ProfileId -ne 'release-windows'
$script:stage7EvidenceRoot = $null
$script:stage7EditorEvidencePath = $null
$script:trackedFileTransaction = $null

if ([string]::IsNullOrWhiteSpace($env:TGF_RESOURCE_VERSION)) {
    $env:TGF_RESOURCE_VERSION = $PackageVersion
}
if ([string]::IsNullOrWhiteSpace($env:TGF_CODE_VERSION)) {
    $env:TGF_CODE_VERSION = $PackageVersion
}
Assert-SafeIdentityValue -Value $env:TGF_RESOURCE_VERSION -Name 'TGF_RESOURCE_VERSION'
Assert-SafeIdentityValue -Value $env:TGF_CODE_VERSION -Name 'TGF_CODE_VERSION'
if ($env:TGF_RESOURCE_VERSION -cne $PackageVersion -or
    $env:TGF_CODE_VERSION -cne $PackageVersion) {
    throw 'TGF_RESOURCE_VERSION、TGF_CODE_VERSION 与 PackageVersion 必须完全一致。'
}

$headRevision = (& git -C $script:resolvedProject rev-parse --verify HEAD).Trim()
if ($LASTEXITCODE -ne 0 -or $headRevision -notmatch '^[0-9a-fA-F]{40}$') {
    throw 'CI 无法取得有效的当前源码提交。'
}

if ([string]::IsNullOrWhiteSpace($env:TGF_SOURCE_REVISION)) {
    $env:TGF_SOURCE_REVISION = $headRevision
}
if ($env:TGF_SOURCE_REVISION -notmatch '^[0-9a-fA-F]{40}$' -or
    -not [string]::Equals(
        $env:TGF_SOURCE_REVISION,
        $headRevision,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw "TGF_SOURCE_REVISION 必须与当前 HEAD 完全一致：$headRevision。"
}
$env:TGF_SOURCE_REVISION = $headRevision.ToLowerInvariant()

if ([string]::IsNullOrWhiteSpace($env:TGF_BUILD_NUMBER)) {
    $env:TGF_BUILD_NUMBER = "local-$([DateTimeOffset]::UtcNow.ToUnixTimeSeconds())"
}
Assert-SafeIdentityValue -Value $env:TGF_BUILD_NUMBER -Name 'TGF_BUILD_NUMBER'
$script:preparedContentRoot = Assert-PathInsideRoot `
    -CandidatePath (Join-Path `
        $script:resolvedProject `
        "Artifacts\PreparedContent\$($env:TGF_BUILD_NUMBER)\$ProfileId") `
    -RootPath $script:resolvedProject `
    -Description '准备内容快照目录'

if ($ArchiveExistingBuild) {
    $buildReportPath = Join-Path $script:resolvedProject 'Artifacts\BuildReports\release-android.json'
    if (-not (Test-Path -LiteralPath $buildReportPath -PathType Leaf)) {
        throw "Android 最终归档缺少 Player 构建报告：$buildReportPath。"
    }

    $buildReport = Get-Content -LiteralPath $buildReportPath -Raw -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    $aabPath = Join-Path $script:resolvedProject 'Builds\Release\Android\TGFFramework.aab'
    $actualAabPath = if (Test-Path -LiteralPath $aabPath -PathType Leaf) {
        (Resolve-Path -LiteralPath $aabPath).Path
    }
    else {
        string.Empty
    }
    if ([string]$buildReport.profileId -cne 'release-android' -or
        [string]$buildReport.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$buildReport.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$buildReport.result -cne 'Succeeded' -or
        [string]$buildReport.actualPlatform -cne 'Android' -or
        $buildReport.platformMatches -isnot [bool] -or
        -not [bool]$buildReport.platformMatches -or
        $buildReport.outputPathMatches -isnot [bool] -or
        -not [bool]$buildReport.outputPathMatches -or
        $buildReport.connectWithProfiler -isnot [bool] -or
        [bool]$buildReport.connectWithProfiler -or
        $buildReport.connectWithProfilerRequested -isnot [bool] -or
        [bool]$buildReport.connectWithProfilerRequested -or
        [string]$buildReport.actualOutputPath -cne $actualAabPath) {
        throw 'Android 最终归档的 Player 构建报告身份、真实平台、输出路径或 Profiler 关闭状态不匹配。'
    }

    $preparedRoot = Assert-PreparedReleaseAndroidContent
    $preparedStreamingManifestPath = Join-Path `
        $preparedRoot `
        'Manifests\StreamingAssets\BuildManifest.json'
    $preparedBootstrapManifestPath = Join-Path `
        $preparedRoot `
        'Manifests\BootstrapPackage\BuildManifest.json'
    $preparedStreamingHash = (Get-FileHash `
            -LiteralPath $preparedStreamingManifestPath `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    $preparedBootstrapHash = (Get-FileHash `
            -LiteralPath $preparedBootstrapManifestPath `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    $preparedManifest = Get-Content `
        -LiteralPath $preparedStreamingManifestPath `
        -Raw `
        -Encoding UTF8 |
        ConvertFrom-Json -Depth 16
    if ($preparedStreamingHash -cne $preparedBootstrapHash -or
        [string]$preparedManifest.profileId -cne 'release-android' -or
        [string]$preparedManifest.buildNumber -cne $env:TGF_BUILD_NUMBER -or
        [string]$preparedManifest.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
        [string]$preparedManifest.resourceVersion -cne $PackageVersion -or
        [string]$preparedManifest.codeVersion -cne $PackageVersion -or
        [string]$preparedManifest.manifestSha256 -cne [string]$buildReport.manifestSha256) {
        throw 'Android 准备内容的双清单、版本、HEAD 或 BuildReport 清单摘要身份不匹配。'
    }

    Invoke-Checked -Description 'Android 最终归档前重新复核当前 AAB 结构、清单与受信签名' -Action {
        & pwsh -NoProfile `
            -File (Join-Path $script:resolvedProject 'Tools\Build\Test-AndroidAppBundle.ps1') `
            -ProjectPath $script:resolvedProject `
            -AabPath $aabPath `
            -ExpectedManifestPath $preparedStreamingManifestPath `
            -ExpectedCertificateSha256 $env:TGF_ANDROID_CERTIFICATE_SHA256 `
            -RequireTrustedCertificate
    }

    [void](Assert-ReleaseAndroidDeviceEvidence)
    $script:playerBuildCompleted = $true
    $script:platformSmokeCompleted = $true
    $script:stage7CaptureCompleted = $true
    Push-Location $script:resolvedProject
    try {
        New-FrameworkArchive
    }
    finally {
        Pop-Location
    }

    if (-not $script:workspaceInitiallyClean -or -not (Test-CleanWorkspace) -or
        -not $script:archiveCompleted) {
        throw 'Android 最终归档完成后工作区不干净或归档状态不完整，拒绝输出完整 CI 成功标记。'
    }

    Write-Output (
        "[FRAMEWORK_CI_READY] profile=$ProfileId target=$($script:target) " +
        'playerBuilt=True platformSmoke=True archive=True externalDeviceEvidence=True')
    return
}

$workflowGateVerificationNonce = [Guid]::NewGuid().ToString('N')
$workflowGateContractProcess = [System.Diagnostics.Process]::new()
$workflowGateContractProcess.StartInfo = [System.Diagnostics.ProcessStartInfo]::new()
$workflowGateContractProcess.StartInfo.FileName = `
    [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
$workflowGateContractProcess.StartInfo.UseShellExecute = $false
$workflowGateContractProcess.StartInfo.CreateNoWindow = $true
$workflowGateContractProcess.StartInfo.RedirectStandardOutput = $true
$workflowGateContractProcess.StartInfo.RedirectStandardError = $true
[void]$workflowGateContractProcess.StartInfo.ArgumentList.Add('-NoProfile')
[void]$workflowGateContractProcess.StartInfo.ArgumentList.Add('-NonInteractive')
[void]$workflowGateContractProcess.StartInfo.ArgumentList.Add('-File')
[void]$workflowGateContractProcess.StartInfo.ArgumentList.Add(
    (Join-Path $PSScriptRoot 'Test-FrameworkWorkflowGate.ps1'))
[void]$workflowGateContractProcess.StartInfo.ArgumentList.Add('-VerificationNonce')
[void]$workflowGateContractProcess.StartInfo.ArgumentList.Add($workflowGateVerificationNonce)

$workflowGateContractOutput = @()
$workflowGateContractStandardError = ''
$workflowGateContractExitCode = -1
try {
    if (-not $workflowGateContractProcess.Start()) {
        throw '无法启动工作流门禁动态契约进程。'
    }

    $workflowGateContractOutputTask = $workflowGateContractProcess.StandardOutput.ReadToEndAsync()
    $workflowGateContractErrorTask = $workflowGateContractProcess.StandardError.ReadToEndAsync()
    if (-not $workflowGateContractProcess.WaitForExit(180000)) {
        try {
            $workflowGateContractProcess.Kill($true)
        }
        catch {
            Write-Warning "终止工作流门禁动态契约进程树失败：$($_.Exception.Message)"
        }
        [void]$workflowGateContractProcess.WaitForExit(5000)
        throw '工作流门禁动态契约在 180 秒内未完成，已尝试终止其进程树。'
    }

    $workflowGateContractProcess.WaitForExit()
    $workflowGateContractStandardOutput = `
        $workflowGateContractOutputTask.GetAwaiter().GetResult()
    $workflowGateContractStandardError = `
        $workflowGateContractErrorTask.GetAwaiter().GetResult()
    $workflowGateContractOutput = @(
        $workflowGateContractStandardOutput -split '\r?\n' |
            Where-Object { $_ -cne '' })
    $workflowGateContractExitCode = $workflowGateContractProcess.ExitCode
}
finally {
    $workflowGateContractProcess.Dispose()
}
$expectedWorkflowGateContractOutput = @(
    "[FRAMEWORK_WORKFLOW_GATE_ASSERT_CASES_READY] nonce=$workflowGateVerificationNonce cases=16",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=windows-development result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=windows-release result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=android-development result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=android-release-partial result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=android-release-final result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=webgl result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=ios result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=nonzero result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=missing result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=duplicate result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=wrong-profile result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=lower-case result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=source-mismatch result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=git-optional-locks-safe result=accepted",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=git-optional-locks-unsafe result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$workflowGateVerificationNonce case=git-environment-redirect result=rejected",
    "[FRAMEWORK_WORKFLOW_GATE_CONTRACT_READY] nonce=$workflowGateVerificationNonce")
$workflowGateContractMatches = $workflowGateContractOutput.Count -eq
    $expectedWorkflowGateContractOutput.Count
if ($workflowGateContractMatches) {
    for ($index = 0; $index -lt $expectedWorkflowGateContractOutput.Count; $index++) {
        if ([string]$workflowGateContractOutput[$index] -cne
            [string]$expectedWorkflowGateContractOutput[$index]) {
            $workflowGateContractMatches = $false
            break
        }
    }
}
if ($workflowGateContractExitCode -ne 0 -or -not $workflowGateContractMatches) {
    throw (
        "工作流门禁动态契约失败，退出码：$workflowGateContractExitCode。" +
        "标准错误：$workflowGateContractStandardError")
}
$workflowGateContractOutput | Write-Output

$transactionTestOutput = @(& pwsh -NoProfile `
    -File (Join-Path $PSScriptRoot 'Test-FrameworkTrackedFileTransaction.ps1'))
if ($LASTEXITCODE -ne 0 -or
    ($transactionTestOutput -join [Environment]::NewLine) -notmatch
        '\[FRAMEWORK_TRACKED_TRANSACTION_TEST_READY\]') {
    throw '受跟踪文件事务自测没有返回严格成功标记。'
}
$transactionTestOutput | Write-Output

$transactionSnapshotRoot = Join-Path `
    $script:resolvedProject `
    "Artifacts\CITransactions\$($env:TGF_BUILD_NUMBER)-$ProfileId-$([Guid]::NewGuid().ToString('N'))"
$script:trackedFileTransaction = New-FrameworkTrackedFileTransaction `
    -ProjectRoot $script:resolvedProject `
    -SnapshotRoot $transactionSnapshotRoot `
    -ExcludedRelativePaths $script:frozenGitStatusExcludedRelativePaths
$pipelineFailure = $null
$cleanupFailure = $null
Push-Location $script:resolvedProject
try {
    Invoke-Checked -Description '包锁定与官方版本门禁' -Action {
        & pwsh -NoProfile -File 'Tools\Validation\Test-PackageLock.ps1'
    }

    Invoke-Checked -Description '包版本参数绑定与跨进程传递契约' -Action {
        & pwsh -NoProfile -File 'Tools\Build\Test-PackageVersionContracts.ps1'
    }

    Invoke-Checked -Description '发布归档六包 Catalog 闭包契约' -Action {
        & pwsh -NoProfile -File 'Tools\Build\Test-ReleaseArchiveContracts.ps1'
    }

    Invoke-Checked -Description '四平台 Player 冒烟动态正负契约' -Action {
        & ([System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName) `
            -NoProfile `
            -File 'Tools\Build\Test-PlayerSmokeContracts.ps1' `
            -RequiredNodeMajor $RequiredNodeMajor
    }

    $nugetArguments = @(
        '-NoProfile',
        '-File',
        'Tools\Validation\Test-NuGetCleanRestore.ps1',
        '-ProjectPath',
        $script:resolvedProject
    )
    if (-not $RunNuGetCleanRestore) {
        $nugetArguments += '-RestoreOnly'
    }
    $nugetDescription = if ($RunNuGetCleanRestore) {
        'NuGetForUnity 清洁恢复'
    }
    else {
        'NuGetForUnity 锁定恢复'
    }
    Invoke-Checked -Description $nugetDescription -Action {
        & pwsh @nugetArguments
    }

    Invoke-Checked -Description 'Luban 数据负向校验' -Action {
        & pwsh -NoProfile -File 'Tools\Luban\Scripts\Test-LubanValidation.ps1'
    }
    Invoke-Checked -Description 'Luban 确定性生成' -Action {
        & pwsh -NoProfile -File 'Tools\Luban\Scripts\Test-LubanDeterminism.ps1'
    }
    Invoke-Checked -Description 'Luban 正式生成物逐文件复核' -Action {
        & pwsh -NoProfile -File 'Tools\Luban\Scripts\Test-LubanFormalOutputs.ps1'
    }
    Invoke-Checked -Description 'TGF 服务端与 Unity 契约同步' -Action {
        & pwsh -NoProfile -File 'Tools\TGF\Sync-TGFUnityProtocol.ps1' -Check
    }
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Stage3.Stage3YooAssetProjectGenerator.Generate' `
        -LogName 'stage3-project-generation.log'
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Stage4.Stage4AssetGenerator.GenerateForCli' `
        -LogName 'stage4-generation.log'
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Stage5.Stage5LocalizationAssetGenerator.GenerateForCli' `
        -LogName 'stage5-generation.log'
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Build.FrameworkBuildProfileGenerator.GenerateForCli' `
        -LogName 'stage9-profile-generation.log'

    if (-not $AllowDirtyWorkspace) {
        Assert-CleanTrackedWorkspace
    }

    if ($RunStage7WindowsPlayerCapture) {
        $script:stage7EditorEvidencePath = Join-Path `
            $script:resolvedProject `
            "Artifacts\Stage7\Editor\$($env:TGF_BUILD_NUMBER)-development-windows.json"
        Remove-FreshArtifactTarget `
            -Path $script:stage7EditorEvidencePath `
            -AllowedRoot (Join-Path $script:resolvedProject 'Artifacts\Stage7')
        Invoke-Checked -Description 'Stage7 本轮 Editor 固定预算基准' -Action {
            $editorBenchmarkOutput = @(& pwsh -NoProfile `
                -File 'Tools\Stage7\Invoke-Stage7EditorBenchmark.ps1' `
                -ProjectPath $script:resolvedProject `
                -MaxJobsMedianMilliseconds 250.0 `
                -MaxJobsToManagedRatio 12.0 `
                -OutputPath $script:stage7EditorEvidencePath |
                Tee-Object -FilePath 'Logs\CI\stage7-editor-benchmark.log')
            if ($LASTEXITCODE -ne 0 -or
                ($editorBenchmarkOutput -join [Environment]::NewLine) -notmatch
                    '\[FRAMEWORK_STAGE7_EDITOR_BENCHMARK_READY\]') {
                throw 'Stage7 本轮 Editor 基准未返回严格成功标记。'
            }
        }

        $editorBenchmarkReportPath = Join-Path `
            $script:resolvedProject `
            'Logs\Stage7\benchmark-report.json'
        $editorBenchmarkReport = Get-Content `
            -LiteralPath $editorBenchmarkReportPath `
            -Raw `
            -Encoding UTF8 |
            ConvertFrom-Json -Depth 16
        $editorEvidence = Get-Content `
            -LiteralPath $script:stage7EditorEvidencePath `
            -Raw `
            -Encoding UTF8 |
            ConvertFrom-Json -Depth 16
        if ([string]$editorBenchmarkReport.schemaVersion -cne '2' -or
            [string]$editorBenchmarkReport.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
            [string]$editorEvidence.targetPlatform -cne 'Editor' -or
            [string]$editorEvidence.benchmark.sourceRevision -cne $env:TGF_SOURCE_REVISION -or
            $editorEvidence.passed -isnot [bool] -or
            -not [bool]$editorEvidence.passed) {
            throw 'Stage7 本轮 Editor 基准或性能证据的 HEAD 身份、平台、schema 或通过状态不匹配。'
        }
        Write-Output "[FRAMEWORK_STAGE7_EDITOR_IDENTITY_READY] sourceRevision=$($env:TGF_SOURCE_REVISION) evidence=$($script:stage7EditorEvidencePath)"
    }

    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Stage4.Stage4StaticValidator.ValidateForCli' `
        -LogName 'stage4-static.log'
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Stage5.Stage5StaticValidator.ValidateForCli' `
        -LogName 'stage5-static.log'
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Stage7.Stage7StaticValidator.ValidateForCli' `
        -LogName 'stage7-static.log'
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Build.FrameworkBuildStaticValidator.ValidateForCli' `
        -LogName 'stage9-static.log'
    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Validation.Architecture.ArchitectureDependencyScan.RunBatch' `
        -LogName 'architecture-dependency-scan.log'

    Invoke-Checked -Description 'TGF Unity 客户端静态编译' -Action {
        & pwsh -NoProfile -File 'Tools\TGF\Test-TGFUnityClientStatic.ps1'
    }

    Remove-FreshArtifactTarget `
        -Path (Join-Path $script:resolvedProject "Logs\Stage3Validation\yooasset-EditorSimulate-$($script:target).log") `
        -AllowedRoot (Join-Path $script:resolvedProject 'Logs\Stage3Validation')
    Invoke-Checked -Description "YooAsset 六包 EditorSimulate/$($script:target)" -Action {
        & pwsh -NoProfile -File 'Tools\YooAsset\Invoke-BuildPackages.ps1' `
            -Pipeline EditorSimulate `
            -Target $script:target `
            -PackageVersion $PackageVersion
    }

    Invoke-UnityTestSuite `
        -Mode EditMode `
        -ResultPath (Join-Path $script:testRoot 'editmode.xml')
    Invoke-UnityTestSuite `
        -Mode PlayMode `
        -ResultPath (Join-Path $script:testRoot 'playmode.xml') `
        -RequiredSkippedFullName @(
            'TGF.Game.Tests.PlayMode.Stage6.Stage6TgfIntegrationTests.真实参考服应完成握手鉴权心跳回显和推送')

    Remove-FreshArtifactTarget `
        -Path (Join-Path $script:resolvedProject "Logs\Stage3Validation\hybridclr-$($script:target).log") `
        -AllowedRoot (Join-Path $script:resolvedProject 'Logs\Stage3Validation')
    Invoke-Checked -Description "HybridCLR Generate All/$($script:target)" -Action {
        & pwsh -NoProfile -File 'Tools\HybridCLR\Invoke-GenerateAll.ps1' -Target $script:target
    }

    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Build.FrameworkBuildManifestGenerator.GenerateForCli' `
        -LogName 'build-manifest.log' `
        -ExtraArguments @('-tgfBuildProfile', $ProfileId)

    Remove-FreshArtifactTarget `
        -Path (Join-Path $script:resolvedProject "Logs\Stage3Validation\yooasset-SBP-$($script:target).log") `
        -AllowedRoot (Join-Path $script:resolvedProject 'Logs\Stage3Validation')
    Invoke-Checked -Description "YooAsset 六包 SBP/$($script:target)" -Action {
        $yooAssetArguments = @(
            '-NoProfile',
            '-File',
            'Tools\YooAsset\Invoke-BuildPackages.ps1',
            '-Pipeline',
            'SBP',
            '-Target',
            $script:target,
            '-PackageVersion',
            $PackageVersion
        )
        if ($ProfileId -in @('development-windows', 'development-android')) {
            $yooAssetArguments += '-IncludeSymbols'
        }
        & pwsh @yooAssetArguments
    }

    Invoke-UnityMethod `
        -Method 'TGF.Game.Editor.Build.FrameworkReleaseCompatibilityValidator.ValidateForCli' `
        -LogName 'release-compatibility.log' `
        -ExtraArguments @(
            '-tgfBuildProfile',
            $ProfileId,
            '-stage3PackageVersion',
            $PackageVersion
        )

    if ($RunNetworkIntegration) {
        $networkResultPath = Join-Path $script:testRoot 'stage6-tgf-unity-integration.xml'
        Remove-FreshArtifactTarget -Path $networkResultPath -AllowedRoot $script:testRoot
        $networkNotBeforeUtc = [DateTimeOffset]::UtcNow.AddSeconds(-2)
        Invoke-Checked -Description '真实 TGF 参考服 Unity 联调' -Action {
            & pwsh -NoProfile -File 'Tools\TGF\Test-TGFUnityIntegration.ps1'
        }
        Invoke-Checked -Description '真实 TGF 联调 NUnit XML 门禁' -Action {
            & pwsh -NoProfile -File 'Tools\Validation\Test-NUnitReport.ps1' `
                -ResultPath $networkResultPath `
                -ExpectedPlatform PlayMode `
                -NotBeforeUtc $networkNotBeforeUtc.ToString('o') `
                -MinimumTotal 2
        }
    }

    if (-not $SkipPlayerBuild) {
        $playerArchiveRoot = Join-Path $script:resolvedProject $script:playerArchiveRoots[$ProfileId]
        if (Test-Path -LiteralPath $playerArchiveRoot) {
            throw "Player 输出目录已存在，为避免混入旧产物而拒绝构建：$playerArchiveRoot。"
        }

        Invoke-Checked -Description "IL2CPP Player 构建/$ProfileId" -Action {
            & pwsh -NoProfile -File 'Tools\Build\Invoke-FrameworkBuild.ps1' `
                -ProfileId $ProfileId `
                -PackageVersion $PackageVersion `
                -UsePreparedContent
        }
        $script:playerBuildCompleted = $true

        if ($ProfileId -eq 'release-windows') {
            Invoke-Checked -Description 'Windows Authenticode 外部签名与时间戳复核' -Action {
                & pwsh -NoProfile -File 'Tools\Build\Invoke-WindowsAuthenticodeSigning.ps1' `
                    -PlayerPath 'Builds\Release\Windows\TGFFramework.exe'
            }
            $script:externalSigningCompleted = $true
        }

        # Player 必须只读取已嵌入的 BuildManifest，不能继承构建进程的端点覆盖。
        Clear-PlayerRuntimeOverrides
        $script:smokeStartedUtc = [DateTime]::UtcNow
        switch ($ProfileId) {
            { $_ -in @('development-windows', 'release-windows') } {
                Invoke-Checked -Description 'Windows IL2CPP 完整启动冒烟' -Action {
                    $playerPath = if ($ProfileId -eq 'release-windows') {
                        'Builds\Release\Windows\TGFFramework.exe'
                    }
                    else {
                        'Builds\Development\Windows\TGFFramework.exe'
                    }
                    & pwsh -NoProfile -File 'Tools\Build\Invoke-WindowsPlayerSmoke.ps1' `
                        -PlayerPath $playerPath `
                        -RequireDotweenAot
                }
                $script:platformSmokeCompleted = $true

                if ($ProfileId -eq 'development-windows' -and $RunStage7WindowsPlayerCapture) {
                    if ([string]$env:TGF_CONNECT_PROFILER -cne '1') {
                        throw 'Stage7 Windows Player 真实性能采集要求在构建前固定 TGF_CONNECT_PROFILER=1。'
                    }

                    $script:stage7EvidenceRoot = Join-Path `
                        $script:resolvedProject `
                        "Artifacts\Stage7\Windows\$($env:TGF_BUILD_NUMBER)-development-windows"
                    Invoke-Checked -Description 'Stage7 Windows Player 真实性能与内存预算' -Action {
                        $captureOutput = @(& pwsh -NoProfile -File 'Tools\Stage7\Invoke-Stage7WindowsPlayerCapture.ps1' `
                            -PlayerPath 'Builds\Development\Windows\TGFFramework.exe' `
                            -BuildProfile 'development-windows' `
                            -BuildReportPath 'Artifacts\BuildReports\development-windows.json' `
                            -OutputDirectory $script:stage7EvidenceRoot `
                            -MaxMainThreadMedianMilliseconds 16.667 `
                            -MaxRenderThreadMedianMilliseconds 16.667 `
                            -MaxWorkerMedianMilliseconds 4.0 `
                            -MaxGcAllocBytesPerFrame 1024 `
                            -MaxNativePeakBytes 1500000000 `
                            -MaxNativeAfterShutdownBytes 1000000000 |
                            Tee-Object -FilePath 'Logs\CI\stage7-windows-player-capture.log')
                        if ($LASTEXITCODE -ne 0 -or
                            ($captureOutput -join [Environment]::NewLine) -notmatch
                                '\[FRAMEWORK_STAGE7_WINDOWS_PLAYER_CAPTURE_READY\]') {
                            throw 'Stage7 Windows Player 采集未返回严格成功标记。'
                        }
                    }
                    $script:stage7CaptureCompleted = $true
                }
                break
            }
            'development-android' {
                $androidArguments = @(
                    '-NoProfile',
                    '-File',
                    'Tools\Build\Invoke-AndroidPlayerSmoke.ps1',
                    '-ExpectedManifestPath',
                    'Assets\StreamingAssets\tgf\BuildManifest.json'
                )
                if (-not [string]::IsNullOrWhiteSpace($env:TGF_ANDROID_DEVICE_SERIAL)) {
                    $androidArguments += @('-DeviceSerial', $env:TGF_ANDROID_DEVICE_SERIAL)
                }
                if ($RequirePlatformSmoke) {
                    $androidArguments += @('-RequireDeviceSmoke', '-CleanInstall')
                }
                Invoke-Checked -Description 'Android IL2CPP 设备完整启动冒烟' -Action {
                    & pwsh @androidArguments
                }
                $script:platformSmokeCompleted = [bool]$RequirePlatformSmoke
                break
            }
            'release-android' {
                $bundleArguments = @(
                    '-NoProfile',
                    '-File',
                    'Tools\Build\Test-AndroidAppBundle.ps1',
                    '-AabPath',
                    'Builds\Release\Android\TGFFramework.aab',
                    '-ExpectedManifestPath',
                    'Assets\StreamingAssets\tgf\BuildManifest.json'
                )
                if (-not [string]::IsNullOrWhiteSpace($env:TGF_ANDROID_CERTIFICATE_SHA256)) {
                    $bundleArguments += @(
                        '-ExpectedCertificateSha256',
                        $env:TGF_ANDROID_CERTIFICATE_SHA256)
                }
                if ($RequirePlatformSmoke) {
                    $bundleArguments += '-RequireTrustedCertificate'
                }
                Invoke-Checked -Description 'Android AAB 结构、清单与签名门禁' -Action {
                    & pwsh @bundleArguments
                }
                if ($RequirePlatformSmoke) {
                    throw '[FRAMEWORK_ANDROID_AAB_DEVICE_SMOKE_BLOCKED] AAB 不能直接安装到设备，当前仓库没有经过锁定和核验的 bundletool 设备安装链路；结构与签名门禁不能伪装成真实设备冒烟。'
                }
                Write-Output '[FRAMEWORK_ANDROID_AAB_BUILD_ONLY_READY] 已完成 AAB 结构、内嵌身份与签名门禁；未把 AAB 静态证据伪装成真实设备冒烟。'
                break
            }
            'webgl-minigame' {
                Invoke-Checked -Description '恢复锁定的 WebGL Playwright/Chromium 工具' -Action {
                    & pwsh -NoProfile -File 'Tools\Build\Restore-WebGLSmokeTool.ps1'
                }
                Invoke-Checked -Description 'WebGL IL2CPP 浏览器完整启动冒烟' -Action {
                    & pwsh -NoProfile -File 'Tools\Build\Invoke-WebGLPlayerSmoke.ps1'
                }
                $script:platformSmokeCompleted = $true
                break
            }
            'release-ios' {
                $iosArguments = @(
                    '-NoProfile',
                    '-File',
                    'Tools\Build\Invoke-iOSPlayerSmoke.ps1'
                )
                if ($RequirePlatformSmoke) {
                    $iosArguments += @('-BuildWithXcode', '-RunOnDevice')
                    if (-not [string]::IsNullOrWhiteSpace($env:TGF_IOS_TEAM_ID)) {
                        $iosArguments += @('-TeamId', $env:TGF_IOS_TEAM_ID)
                    }
                    if (-not [string]::IsNullOrWhiteSpace($env:TGF_IOS_DEVICE_ID)) {
                        $iosArguments += @('-DeviceId', $env:TGF_IOS_DEVICE_ID)
                    }
                }
                Invoke-Checked -Description 'iOS Xcode 编译签名与真实设备完整启动冒烟' -Action {
                    & pwsh @iosArguments
                }
                $script:platformSmokeCompleted = [bool]$RequirePlatformSmoke
                if (-not $RequirePlatformSmoke) {
                    Write-Output '[FRAMEWORK_IOS_BUILD_ONLY_READY] 已完成 Xcode 工程结构门禁；未把结构检查伪装成签名编译或真实设备冒烟。'
                }
                break
            }
        }
    }

    if ($ProfileId -eq 'release-android' -and $script:playerBuildCompleted) {
        Save-PreparedReleaseAndroidContent
    }

    if (-not $SkipArchive) {
        New-FrameworkArchive
    }

    if ($RunStage3SamePlayerDemo) {
        if (-not $script:playerBuildCompleted -or
            -not $script:platformSmokeCompleted -or
            -not $script:stage7CaptureCompleted -or
            -not $script:archiveCompleted) {
            throw '阶段三同一 Player 演示只能在标准 Player 冒烟、Stage7 与标准归档全部完成后执行。'
        }

        $demoCiLogPath = Join-Path $script:logRoot 'stage3-hotupdate-demo.log'
        Remove-FreshArtifactTarget -Path $demoCiLogPath -AllowedRoot $script:logRoot
        $demoStartedUtc = [DateTime]::UtcNow
        Invoke-Checked -Description '阶段三同一 Player 代码、配置与普通资源热更新演示' -Action {
            $demoOutput = @(& pwsh -NoProfile `
                    -File 'Tools\HybridCLR\Invoke-HotUpdateDemo.ps1' `
                    -ProjectPath $script:resolvedProject 2>&1 |
                    Tee-Object -FilePath $demoCiLogPath |
                    ForEach-Object { $_.ToString() })
            $demoExitCode = $LASTEXITCODE
            $demoText = $demoOutput -join [Environment]::NewLine
            if ($demoExitCode -ne 0) {
                throw "阶段三同一 Player 演示失败，退出码：$demoExitCode；日志：$demoCiLogPath。"
            }
            Assert-Stage3SamePlayerDemoEvidence `
                -NotBeforeUtc $demoStartedUtc `
                -InvocationOutput $demoText
        }
        $script:stage3SamePlayerDemoCompleted = $true
    }
}
catch {
    $pipelineFailure = $_
}
finally {
    $cleanupErrors = [Collections.Generic.List[string]]::new()
    $changesBeforeRestore = @()
    try {
        $changesBeforeRestore = @(Get-FrameworkTrackedFileTransactionChanges `
                -Transaction $script:trackedFileTransaction)
    }
    catch {
        $cleanupErrors.Add("事务变更审计失败：$($_.Exception.Message)")
    }

    $transactionRestored = $false
    try {
        Restore-FrameworkTrackedFileTransaction -Transaction $script:trackedFileTransaction
        $transactionRestored = $true
    }
    catch {
        $cleanupErrors.Add("事务字节恢复失败：$($_.Exception.Message)")
    }

    try {
        Write-TrackedFileTransactionAudit `
            -Transaction $script:trackedFileTransaction `
            -ChangesBeforeRestore $changesBeforeRestore `
            -Restored $transactionRestored `
            -RestorationError ($cleanupErrors -join [Environment]::NewLine)
    }
    catch {
        $cleanupErrors.Add("事务报告写入失败：$($_.Exception.Message)")
    }

    try {
        Restore-PlayerRuntimeOverrides
    }
    catch {
        $cleanupErrors.Add("Player 运行时环境恢复失败：$($_.Exception.Message)")
    }

    try {
        Pop-Location
    }
    catch {
        $cleanupErrors.Add("CI 工作目录恢复失败：$($_.Exception.Message)")
    }

    if ($cleanupErrors.Count -gt 0) {
        $cleanupFailure = $cleanupErrors -join [Environment]::NewLine
    }
}

if (-not [string]::IsNullOrWhiteSpace([string]$cleanupFailure)) {
    throw "CI 清理事务失败，拒绝继续：$cleanupFailure"
}
if ($null -ne $pipelineFailure) {
    throw $pipelineFailure
}

$workspaceFinallyClean = Test-CleanWorkspace
$stage7RequirementSatisfied = $ProfileId -ne 'development-windows' -or
    $script:stage7CaptureCompleted
$stage3DemoRequirementSatisfied = $ProfileId -ne 'development-windows' -or
    $script:stage3SamePlayerDemoCompleted
$complete = $script:workspaceInitiallyClean -and
    $workspaceFinallyClean -and
    $script:playerBuildCompleted -and
    $script:platformSmokeCompleted -and
    $script:archiveCompleted -and
    $script:externalSigningCompleted -and
    $stage7RequirementSatisfied -and
    $stage3DemoRequirementSatisfied
if ($complete) {
    Write-Output (
        "[FRAMEWORK_CI_READY] profile=$ProfileId target=$($script:target) " +
        "playerBuilt=$($script:playerBuildCompleted) platformSmoke=$($script:platformSmokeCompleted) " +
        "archive=$($script:archiveCompleted) stage7=$stage7RequirementSatisfied " +
        "stage3SamePlayerDemo=$stage3DemoRequirementSatisfied " +
        "externalSigning=$($script:externalSigningCompleted)")
}
else {
    $partialMarker = (
        "[FRAMEWORK_CI_PARTIAL_READY] profile=$ProfileId target=$($script:target) " +
        "workspaceInitiallyClean=$($script:workspaceInitiallyClean) workspaceFinallyClean=$workspaceFinallyClean " +
        "playerBuilt=$($script:playerBuildCompleted) platformSmoke=$($script:platformSmokeCompleted) " +
        "archive=$($script:archiveCompleted) stage7=$stage7RequirementSatisfied " +
        "stage3SamePlayerDemo=$stage3DemoRequirementSatisfied " +
        "externalSigning=$($script:externalSigningCompleted)")
    Write-Output $partialMarker
    if ($RequireComplete) {
        throw '当前执行只完成部分门禁；-RequireComplete 禁止把部分结果作为完整 CI 成功。'
    }
}

[CmdletBinding()]
param(
    [string]$XcodeProjectPath = (Join-Path $PSScriptRoot '..\..\Builds\Release\iOS'),

    [string]$ExpectedManifestPath = (Join-Path $PSScriptRoot '..\..\Assets\StreamingAssets\tgf\BuildManifest.json'),

    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [switch]$BuildWithXcode,

    [switch]$RunOnDevice,

    [string]$TeamId = $env:TGF_IOS_TEAM_ID,

    [string]$DeviceId = '',

    [string]$Scheme = 'Unity-iPhone',

    [ValidateSet('Debug', 'Release')]
    [string]$Configuration = 'Release',

    [string]$DerivedDataPath = '',

    [switch]$AllowProvisioningUpdates,

    [ValidateRange(10, 600)]
    [int]$DeviceSmokeTimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert-RequiredPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Root,

        [Parameter(Mandatory = $true)]
        [string]$RelativePath,

        [Parameter(Mandatory = $true)]
        [ValidateSet('Leaf', 'Container')]
        [string]$PathType
    )

    $candidate = Join-Path $Root $RelativePath
    if (-not (Test-Path -LiteralPath $candidate -PathType $PathType)) {
        throw "iOS Xcode 工程缺少必需的 $PathType：$RelativePath。"
    }

    return $candidate
}

function Invoke-NativeChecked {
    param(
        [Parameter(Mandatory = $true)]
        [string]$FilePath,

        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,

        [Parameter(Mandatory = $true)]
        [string]$Purpose,

        [string]$LogPath = ''
    )

    if ([string]::IsNullOrWhiteSpace($LogPath)) {
        $outputLines = @(& $FilePath @Arguments 2>&1 | ForEach-Object { $_.ToString() })
    }
    else {
        $outputLines = @(& $FilePath @Arguments 2>&1 |
            Tee-Object -FilePath $LogPath |
            ForEach-Object { $_.ToString() })
    }

    $exitCode = $LASTEXITCODE
    $outputText = $outputLines -join [Environment]::NewLine
    if ($exitCode -ne 0) {
        throw "$Purpose 失败，退出码为 $exitCode。输出：$outputText"
    }

    return $outputText
}

function Read-IosBuildManifest {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$Purpose
    )

    $matches = @(Get-ChildItem `
        -LiteralPath $RootPath `
        -File `
        -Filter 'BuildManifest.json' `
        -Recurse `
        -ErrorAction Stop | Where-Object {
            $_.Directory.Name -eq 'tgf'
        })
    if ($matches.Count -ne 1) {
        throw "$Purpose 必须包含唯一 tgf/BuildManifest.json，实际数量为 $($matches.Count)。"
    }

    try {
        $manifest = Get-Content -LiteralPath $matches[0].FullName -Raw |
            ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "$Purpose BuildManifest.json 无法解析：$($_.Exception.Message)"
    }

    foreach ($requiredField in @(
            'profileId',
            'target',
            'buildNumber',
            'sourceRevision',
            'manifestSha256')) {
        if ($manifest.PSObject.Properties.Name -notcontains $requiredField -or
            [string]::IsNullOrWhiteSpace([string]$manifest.$requiredField)) {
            throw "$Purpose BuildManifest.json 缺少 $requiredField。"
        }
    }

    if ([string]$manifest.target -ne 'Ios') {
        throw "$Purpose BuildManifest target 必须是 Ios，实际为 $($manifest.target)。"
    }

    if ([string]$manifest.manifestSha256 -notmatch '^[0-9a-f]{64}$') {
        throw "$Purpose BuildManifest manifestSha256 格式无效。"
    }

    return $manifest
}

function Assert-NoTgfStructuredFailure {
    param(
        [Parameter(Mandatory = $true)]
        [string]$LogText,

        [Parameter(Mandatory = $true)]
        [string]$LogPath
    )

    $structuredFailurePattern =
        '^[\t ]*(?:(?:\d{4}-\d{2}-\d{2}[\t ]+\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:[+-]\d{4})?[\t ]+[^\r\n]*?\[\d+:\d+\][\t ]+))?\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)'
    $structuredFailureMatch = [regex]::Match(
        $LogText,
        $structuredFailurePattern,
        [System.Text.RegularExpressions.RegexOptions]::Multiline -bor
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if ($structuredFailureMatch.Success) {
        $lineNumber = 1 + [regex]::Matches(
            $LogText.Substring(0, $structuredFailureMatch.Index),
            "`n").Count
        $failureMessage =
            "iOS Player 日志第 $lineNumber 行包含 TGF 结构化 Error/Fatal/Critical 事件，请检查：$LogPath。"
        throw $failureMessage
    }
}

function Assert-SmokeIdentitySequence {
    param(
        [Parameter(Mandatory = $true)]
        [string]$LogText,

        [Parameter(Mandatory = $true)]
        [object]$Manifest,

        [Parameter(Mandatory = $true)]
        [string]$LogPath
    )

    if ($LogText.Contains('[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]', [StringComparison]::Ordinal) -or
        $LogText.Contains('[FRAMEWORK_SMOKE_FAILED]', [StringComparison]::Ordinal)) {
        throw "iOS Player 记录了启动或冒烟失败标记，请检查：$LogPath。"
    }

    foreach ($marker in @(
            '[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]',
            '[FRAMEWORK_SMOKE_FULL_READY]',
            '[FRAMEWORK_SMOKE_SHUTDOWN_READY]')) {
        $markerCount = [regex]::Matches(
            $LogText,
            [regex]::Escape($marker),
            [System.Text.RegularExpressions.RegexOptions]::CultureInvariant).Count
        if ($markerCount -ne 1) {
            throw "iOS Player 日志中的 $marker 必须恰好出现一次，实际为 $markerCount 次，请检查：$LogPath。"
        }
    }

    Assert-NoTgfStructuredFailure -LogText $LogText -LogPath $LogPath

    $identityTokens = @(
        "profileId=`"$($Manifest.profileId)`"",
        "target=`"$($Manifest.target)`"",
        "buildNumber=`"$($Manifest.buildNumber)`"",
        "sourceRevision=`"$($Manifest.sourceRevision)`"",
        "manifestSha256=`"$($Manifest.manifestSha256)`""
    )
    $lines = @($LogText -split "`r?`n")
    $identityIndex = -1
    $messagePackAotIndex = -1
    $fullReadyIndex = -1
    $shutdownReadyIndex = -1
    for ($index = 0; $index -lt $lines.Count; $index++) {
        $line = $lines[$index]
        if ($identityIndex -lt 0 -and $line.Contains('[TGF]', [StringComparison]::Ordinal)) {
            $matchesIdentity = $true
            foreach ($token in $identityTokens) {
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

    if ($identityIndex -lt 0) {
        throw "iOS 设备日志没有携带 Xcode 产物 BuildManifest 身份，请检查：$LogPath。"
    }

    if ($messagePackAotIndex -le $identityIndex) {
        throw "iOS MessagePack IL2CPP AOT 就绪标记没有出现在本轮 BuildManifest 身份之后，请检查：$LogPath。"
    }

    if ($fullReadyIndex -le $messagePackAotIndex) {
        throw "iOS 完整就绪标记没有出现在 MessagePack IL2CPP AOT 就绪之后，请检查：$LogPath。"
    }

    if ($shutdownReadyIndex -le $fullReadyIndex) {
        throw "iOS 安全关闭标记没有出现在完整就绪之后，请检查：$LogPath。"
    }
}

function Assert-ExpectedManifestIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [object]$BuildManifest,

        [Parameter(Mandatory = $true)]
        [string]$ManifestPath,

        [Parameter(Mandatory = $true)]
        [string]$Purpose
    )

    if (-not (Test-Path -LiteralPath $ManifestPath -PathType Leaf)) {
        throw "缺少本轮预期 BuildManifest：$ManifestPath。"
    }

    try {
        $expectedManifest = Get-Content -LiteralPath $ManifestPath -Raw |
            ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "本轮预期 BuildManifest 无法解析：$($_.Exception.Message)"
    }

    $expectedFields = @($expectedManifest.PSObject.Properties.Name | Sort-Object)
    $buildFields = @($BuildManifest.PSObject.Properties.Name | Sort-Object)
    if ([string]::Join('|', $expectedFields) -ne [string]::Join('|', $buildFields)) {
        throw "$Purpose BuildManifest 与本轮预期清单的字段集合不一致。"
    }

    foreach ($field in $expectedFields) {
        if ([string]$expectedManifest.$field -ne [string]$BuildManifest.$field) {
            throw "$Purpose BuildManifest 的 $field 与本轮预期身份不一致。"
        }
    }
}

function Invoke-DeviceLaunch {
    param(
        [Parameter(Mandatory = $true)]
        [string]$XcrunPath,

        [Parameter(Mandatory = $true)]
        [string]$Device,

        [Parameter(Mandatory = $true)]
        [string]$BundleIdentifier,

        [Parameter(Mandatory = $true)]
        [string]$LogPath,

        [Parameter(Mandatory = $true)]
        [int]$TimeoutSeconds,

        [Parameter(Mandatory = $true)]
        [object]$Manifest
    )

    $arguments = @(
        'devicectl',
        'device',
        'process',
        'launch',
        '--device',
        $Device,
        '--terminate-existing',
        '--console',
        $BundleIdentifier,
        '--',
        '-framework-smoke')

    $startParameters = @{
        FilePath = $XcrunPath
        ArgumentList = $arguments
        PassThru = $true
        RedirectStandardOutput = $LogPath
        RedirectStandardError = "$LogPath.stderr"
        NoNewWindow = $true
    }
    $process = Start-Process @startParameters
    $completed = $false
    $shutdownReadyObserved = $false
    try {
        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
        while ([DateTime]::UtcNow -lt $deadline) {
            $standardText = if (Test-Path -LiteralPath $LogPath -PathType Leaf) {
                [string](Get-Content -LiteralPath $LogPath -Raw -ErrorAction SilentlyContinue)
            }
            else {
                ''
            }
            $errorText = if (Test-Path -LiteralPath "$LogPath.stderr" -PathType Leaf) {
                [string](Get-Content -LiteralPath "$LogPath.stderr" -Raw -ErrorAction SilentlyContinue)
            }
            else {
                ''
            }
            $logText = [string]$standardText + [Environment]::NewLine + [string]$errorText

            if ($logText -match '\[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED\]|\[FRAMEWORK_SMOKE_FAILED\]|FATAL EXCEPTION|Fatal signal|Crash!!!') {
                throw "iOS Player 记录了明确启动或冒烟失败标记，请检查：$LogPath。"
            }

            Assert-NoTgfStructuredFailure `
                -LogText $logText `
                -LogPath "${LogPath} 与 ${LogPath}.stderr"

            if ($logText -match '\[FRAMEWORK_SMOKE_SHUTDOWN_READY\]') {
                Assert-SmokeIdentitySequence `
                    -LogText $logText `
                    -Manifest $Manifest `
                    -LogPath "${LogPath} 与 ${LogPath}.stderr"
                $shutdownReadyObserved = $true
            }

            if ($process.HasExited) {
                # --console 会等待应用退出；额外稳定窗口用于刷新退出阶段的最后控制台内容。
                $process.WaitForExit()
                Start-Sleep -Milliseconds 1000
                $finalStandardText = if (Test-Path -LiteralPath $LogPath -PathType Leaf) {
                    [string](Get-Content -LiteralPath $LogPath -Raw -ErrorAction SilentlyContinue)
                }
                else {
                    ''
                }
                $finalErrorText = if (Test-Path -LiteralPath "$LogPath.stderr" -PathType Leaf) {
                    [string](Get-Content -LiteralPath "$LogPath.stderr" -Raw -ErrorAction SilentlyContinue)
                }
                else {
                    ''
                }
                $finalLogText = [string]$finalStandardText +
                    [Environment]::NewLine +
                    [string]$finalErrorText
                if (-not $shutdownReadyObserved -and
                    $finalLogText -notmatch '\[FRAMEWORK_SMOKE_SHUTDOWN_READY\]') {
                    throw "devicectl 在 iOS 安全关闭证据完成前退出，退出码为 $($process.ExitCode)。输出：$finalErrorText"
                }
                if ($process.ExitCode -ne 0) {
                    throw "devicectl 等待 iOS 应用退出后返回非零退出码 $($process.ExitCode)。输出：$finalErrorText"
                }
                if ($finalLogText -match '\[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED\]|\[FRAMEWORK_SMOKE_FAILED\]|FATAL EXCEPTION|Fatal signal|Crash!!!') {
                    throw "iOS Player 最终日志包含明确失败或崩溃证据，请检查：$LogPath。"
                }

                Assert-SmokeIdentitySequence `
                    -LogText $finalLogText `
                    -Manifest $Manifest `
                    -LogPath "${LogPath} 与 ${LogPath}.stderr"
                $completed = $true
                break
            }

            Start-Sleep -Milliseconds 250
        }

        if (-not $completed) {
            throw "iOS 设备冒烟超过 $TimeoutSeconds 秒，未同时取得安全关闭标记与 devicectl 确认的应用退出。"
        }
    }
    finally {
        if (-not $process.HasExited) {
            Stop-Process -Id $process.Id -Force -ErrorAction SilentlyContinue
            try {
                $process.WaitForExit(5000) | Out-Null
            }
            catch {
                # devicectl 可能在状态检查与等待之间自然结束，不影响已写出的设备证据。
            }
        }

        $process.Dispose()
    }
}

if (-not (Test-Path -LiteralPath $XcodeProjectPath -PathType Container)) {
    throw '未找到 iOS Xcode 工程目录，请先执行 release-ios 或显式传入 -XcodeProjectPath。'
}

$resolvedXcodeRoot = (Resolve-Path -LiteralPath $XcodeProjectPath).Path
$resolvedProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
$xcodeManifest = Read-IosBuildManifest -RootPath $resolvedXcodeRoot -Purpose 'iOS Xcode 工程'
Assert-ExpectedManifestIdentity `
    -BuildManifest $xcodeManifest `
    -ManifestPath $ExpectedManifestPath `
    -Purpose 'iOS Xcode 工程'
$manifestIdentity = "profile=$($xcodeManifest.profileId) build=$($xcodeManifest.buildNumber) manifestSha256=$($xcodeManifest.manifestSha256)"
$pbxProjectPath = Assert-RequiredPath `
    -Root $resolvedXcodeRoot `
    -RelativePath 'Unity-iPhone.xcodeproj/project.pbxproj' `
    -PathType Leaf
$infoPlistPath = Assert-RequiredPath -Root $resolvedXcodeRoot -RelativePath 'Info.plist' -PathType Leaf
Assert-RequiredPath -Root $resolvedXcodeRoot -RelativePath 'MainApp' -PathType Container | Out-Null
Assert-RequiredPath -Root $resolvedXcodeRoot -RelativePath 'Classes' -PathType Container | Out-Null
Assert-RequiredPath -Root $resolvedXcodeRoot -RelativePath 'Libraries' -PathType Container | Out-Null
Assert-RequiredPath -Root $resolvedXcodeRoot -RelativePath 'Data' -PathType Container | Out-Null
Assert-RequiredPath -Root $resolvedXcodeRoot -RelativePath 'UnityFramework' -PathType Container | Out-Null
Assert-RequiredPath -Root $resolvedXcodeRoot -RelativePath 'UnityFramework/Info.plist' -PathType Leaf | Out-Null

$pbxProjectText = Get-Content -LiteralPath $pbxProjectPath -Raw
foreach ($requiredTarget in @('Unity-iPhone', 'UnityFramework', 'GameAssembly')) {
    if ($pbxProjectText -notmatch [Regex]::Escape($requiredTarget)) {
        throw "iOS project.pbxproj 缺少 $requiredTarget 目标或引用。"
    }
}

if ($pbxProjectText -notmatch 'PBXNativeTarget' -or
    $pbxProjectText -notmatch 'PBXTargetDependency') {
    throw 'iOS project.pbxproj 缺少原生 Target 或 Unity-iPhone 到 UnityFramework 的依赖记录。'
}

$infoPlistText = Get-Content -LiteralPath $infoPlistPath -Raw
if ($infoPlistText -notmatch 'CFBundleIdentifier' -or
    $infoPlistText -notmatch 'CFBundleExecutable') {
    throw 'iOS 主 Info.plist 缺少 Bundle Identifier 或可执行文件声明。'
}

Write-Output "[FRAMEWORK_IOS_XCODE_STRUCTURE_READY] path=$resolvedXcodeRoot $manifestIdentity"

if ($RunOnDevice -and -not $BuildWithXcode) {
    throw '-RunOnDevice 必须与 -BuildWithXcode 一起使用；静态结构校验不能替代设备冒烟。'
}

if (-not $BuildWithXcode) {
    return
}

if (-not [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::OSX)) {
    throw '[FRAMEWORK_IOS_SMOKE_BLOCKED] Xcode 编译只能在安装完整 Xcode 的 macOS 主机执行。Windows 静态结构校验不能伪装成编译通过。'
}

if ([string]::IsNullOrWhiteSpace($TeamId)) {
    throw '[FRAMEWORK_IOS_SMOKE_BLOCKED] 缺少签名 Team ID。请显式传入 -TeamId 或安全注入 TGF_IOS_TEAM_ID；Xcode 编译禁止无签名降级。'
}

if ($TeamId -notmatch '^[A-Z0-9]{10}$') {
    throw 'Apple Team ID 必须是十位大写字母或数字。'
}

if ($RunOnDevice -and [string]::IsNullOrWhiteSpace($DeviceId)) {
    throw '[FRAMEWORK_IOS_SMOKE_BLOCKED] 设备冒烟必须显式传入 -DeviceId，禁止自动选择或伪造设备证据。'
}

if ($RunOnDevice -and $DeviceId -notmatch '^[A-Fa-f0-9-]{8,64}$') {
    throw 'iOS Device ID 必须是 Xcode/devicectl 显示的十六进制或连字符标识符。'
}

$xcodebuildCommand = Get-Command -Name 'xcodebuild' -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
$xcrunCommand = Get-Command -Name 'xcrun' -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($null -eq $xcodebuildCommand -or $null -eq $xcrunCommand) {
    throw '[FRAMEWORK_IOS_SMOKE_BLOCKED] 未找到完整 Xcode 的 xcodebuild/xcrun。仅安装 Command Line Tools 不满足门禁。'
}

$xcodeVersion = Invoke-NativeChecked `
    -FilePath $xcodebuildCommand.Source `
    -Arguments @('-version') `
    -Purpose '读取 Xcode 版本'

if ([string]::IsNullOrWhiteSpace($DerivedDataPath)) {
    $DerivedDataPath = Join-Path $resolvedProjectPath 'Artifacts/iOSSmoke/DerivedData'
}
elseif (-not [IO.Path]::IsPathRooted($DerivedDataPath)) {
    $DerivedDataPath = Join-Path $resolvedProjectPath $DerivedDataPath
}

$resolvedDerivedDataPath = [IO.Path]::GetFullPath($DerivedDataPath)
if ($resolvedDerivedDataPath -eq $resolvedProjectPath) {
    throw 'iOS DerivedData 不得指向项目根目录。'
}

$logDirectory = Join-Path $resolvedProjectPath 'Logs/PlayerSmoke'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$timestamp = "$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))-$PID"
$buildLogPath = Join-Path $logDirectory "ios-xcodebuild-$timestamp.log"
$destination = if ($RunOnDevice) {
    "platform=iOS,id=$DeviceId"
}
else {
    'generic/platform=iOS'
}

$xcodeArguments = @(
    '-project',
    (Join-Path $resolvedXcodeRoot 'Unity-iPhone.xcodeproj'),
    '-scheme',
    $Scheme,
    '-configuration',
    $Configuration,
    '-destination',
    $destination,
    '-derivedDataPath',
    $resolvedDerivedDataPath,
    "DEVELOPMENT_TEAM=$TeamId",
    'CODE_SIGN_STYLE=Automatic')
if ($AllowProvisioningUpdates) {
    $xcodeArguments += '-allowProvisioningUpdates'
}

$xcodeArguments += 'build'
Invoke-NativeChecked `
    -FilePath $xcodebuildCommand.Source `
    -Arguments $xcodeArguments `
    -Purpose 'Xcode 编译并签名 iOS Player' `
    -LogPath $buildLogPath | Out-Null

$xcodeVersionText = ($xcodeVersion -replace '\s+', ' ').Trim()
$productDirectory = Join-Path $resolvedDerivedDataPath "Build/Products/$Configuration-iphoneos"
if (-not (Test-Path -LiteralPath $productDirectory -PathType Container)) {
    throw "Xcode 构建成功但缺少本轮产品目录：$productDirectory。"
}

$appCandidates = @(Get-ChildItem `
    -LiteralPath $productDirectory `
    -Directory `
    -Filter '*.app' `
    -ErrorAction SilentlyContinue)
if ($appCandidates.Count -ne 1) {
    throw "无法在本轮 Xcode 产品目录确定唯一已签名 .app，实际数量为 $($appCandidates.Count)。"
}

$appPath = $appCandidates[0].FullName
$appManifest = Read-IosBuildManifest -RootPath $appPath -Purpose '已签名 iOS 应用'
Assert-ExpectedManifestIdentity `
    -BuildManifest $appManifest `
    -ManifestPath $ExpectedManifestPath `
    -Purpose '已签名 iOS 应用'

$codesignCommand = Get-Command -Name 'codesign' -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($null -eq $codesignCommand) {
    throw '[FRAMEWORK_IOS_SMOKE_BLOCKED] 未找到 codesign，无法核验已构建应用及其嵌套代码签名。'
}

Invoke-NativeChecked `
    -FilePath $codesignCommand.Source `
    -Arguments @('--verify', '--deep', '--strict', '--verbose=2', $appPath) `
    -Purpose '核验已构建 iOS 应用代码签名' | Out-Null

$codesignDetails = Invoke-NativeChecked `
    -FilePath $codesignCommand.Source `
    -Arguments @('--display', '--verbose=4', $appPath) `
    -Purpose '读取已构建 iOS 应用签名身份'
$teamMatches = [Regex]::Matches(
    $codesignDetails,
    '(?m)^TeamIdentifier=(?<team>[A-Z0-9]{10})\s*$')
if ($teamMatches.Count -ne 1 -or
    -not [string]::Equals(
        $teamMatches[0].Groups['team'].Value,
        $TeamId,
        [StringComparison]::Ordinal)) {
    throw "已构建 iOS 应用的 codesign TeamIdentifier 与请求的 Team ID $TeamId 不一致。"
}

$authorityMatches = [Regex]::Matches(
    $codesignDetails,
    '(?m)^Authority=(?<authority>.+?)\s*$')
if ($authorityMatches.Count -eq 0 -or $codesignDetails -match '(?im)^Signature=adhoc\s*$') {
    throw '已构建 iOS 应用没有可审计的签名 Authority，或仍是 ad-hoc 签名。'
}

$plutilCommand = Get-Command -Name 'plutil' -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($null -eq $plutilCommand) {
    throw '[FRAMEWORK_IOS_SMOKE_BLOCKED] 未找到 plutil，无法从已签名应用确定真实 Bundle Identifier。'
}

$bundleIdentifier = Invoke-NativeChecked `
    -FilePath $plutilCommand.Source `
    -Arguments @('-extract', 'CFBundleIdentifier', 'raw', '-o', '-', (Join-Path $appPath 'Info.plist')) `
    -Purpose '读取已签名应用 Bundle Identifier'
$bundleIdentifier = $bundleIdentifier.Trim()
if ($bundleIdentifier -notmatch '^[A-Za-z][A-Za-z0-9_.-]+$') {
    throw "已签名应用返回无效 Bundle Identifier：$bundleIdentifier。"
}

$profilePath = Join-Path $appPath 'embedded.mobileprovision'
if (-not (Test-Path -LiteralPath $profilePath -PathType Leaf)) {
    throw '已构建 iOS 应用缺少 embedded.mobileprovision，不能证明正式签名与授权范围。'
}

$securityCommand = Get-Command -Name 'security' -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($null -eq $securityCommand) {
    throw '[FRAMEWORK_IOS_SMOKE_BLOCKED] 未找到 macOS security，无法解码并核验 embedded.mobileprovision。'
}

$profilePlist = Invoke-NativeChecked `
    -FilePath $securityCommand.Source `
    -Arguments @('cms', '-D', '-i', $profilePath) `
    -Purpose '解码 iOS Provisioning Profile'
$profileTeamMatch = [Regex]::Match(
    $profilePlist,
    '(?s)<key>TeamIdentifier</key>\s*<array>\s*<string>(?<team>[^<]+)</string>')
if (-not $profileTeamMatch.Success -or
    -not [string]::Equals(
        $profileTeamMatch.Groups['team'].Value.Trim(),
        $TeamId,
        [StringComparison]::Ordinal)) {
    throw "iOS Provisioning Profile 的 TeamIdentifier 与请求的 Team ID $TeamId 不一致。"
}

$profileAppIdentifierMatch = [Regex]::Match(
    $profilePlist,
    '(?s)<key>application-identifier</key>\s*<string>(?<identifier>[^<]+)</string>')
if (-not $profileAppIdentifierMatch.Success) {
    throw 'iOS Provisioning Profile 缺少 application-identifier 授权。'
}

$profileAppIdentifier = $profileAppIdentifierMatch.Groups['identifier'].Value.Trim()
$expectedApplicationIdentifier = "$TeamId.$bundleIdentifier"
if ($profileAppIdentifier.EndsWith('.*', [StringComparison]::Ordinal)) {
    $allowedPrefix = $profileAppIdentifier.Substring(0, $profileAppIdentifier.Length - 1)
    if (-not $expectedApplicationIdentifier.StartsWith($allowedPrefix, [StringComparison]::Ordinal)) {
        throw "iOS Provisioning Profile 通配 application-identifier 不覆盖 $expectedApplicationIdentifier。"
    }
}
elseif (-not [string]::Equals(
        $profileAppIdentifier,
        $expectedApplicationIdentifier,
        [StringComparison]::Ordinal)) {
    throw "iOS Provisioning Profile application-identifier 与 $expectedApplicationIdentifier 不一致。"
}

$expirationMatch = [Regex]::Match(
    $profilePlist,
    '(?s)<key>ExpirationDate</key>\s*<date>(?<expiration>[^<]+)</date>')
$expiration = [DateTimeOffset]::MinValue
if (-not $expirationMatch.Success -or
    -not [DateTimeOffset]::TryParse(
        $expirationMatch.Groups['expiration'].Value,
        [Globalization.CultureInfo]::InvariantCulture,
        [Globalization.DateTimeStyles]::AssumeUniversal,
        [ref]$expiration) -or
    $expiration.ToUniversalTime() -le [DateTimeOffset]::UtcNow) {
    throw 'iOS Provisioning Profile 缺少有效的未来 ExpirationDate。'
}

if ($RunOnDevice -and $profilePlist -notmatch '(?s)<key>ProvisionedDevices</key>\s*<array>') {
    throw '真实 iOS 设备冒烟要求 Provisioning Profile 明确包含 ProvisionedDevices。'
}

$authorityEvidence = @($authorityMatches | ForEach-Object {
        $_.Groups['authority'].Value.Trim() -replace '\s+', '_'
    }) -join ','
Write-Output "[FRAMEWORK_IOS_XCODE_BUILD_READY] destination=$destination app=$appPath bundle=$bundleIdentifier team=$TeamId authority=$authorityEvidence profileExpires=$($expiration.ToUniversalTime().ToString('O')) log=$buildLogPath xcode=$xcodeVersionText $manifestIdentity"

if (-not $RunOnDevice) {
    return
}

$launchHelp = Invoke-NativeChecked `
    -FilePath $xcrunCommand.Source `
    -Arguments @('devicectl', 'device', 'process', 'launch', '--help') `
    -Purpose '核验 devicectl 启动能力'
foreach ($requiredOption in @('--device', '--console', '--terminate-existing')) {
    if ($launchHelp -notmatch [Regex]::Escape($requiredOption)) {
        throw "[FRAMEWORK_IOS_SMOKE_BLOCKED] 当前 Xcode devicectl 不支持必需参数 $requiredOption。"
    }
}

Invoke-NativeChecked `
    -FilePath $xcrunCommand.Source `
    -Arguments @('devicectl', 'device', 'install', 'app', '--device', $DeviceId, $appPath) `
    -Purpose '安装 iOS 应用到指定设备' | Out-Null

$deviceLogPath = Join-Path $logDirectory "ios-device-$timestamp.log"
Invoke-DeviceLaunch `
    -XcrunPath $xcrunCommand.Source `
    -Device $DeviceId `
    -BundleIdentifier $bundleIdentifier `
    -LogPath $deviceLogPath `
    -TimeoutSeconds $DeviceSmokeTimeoutSeconds `
    -Manifest $appManifest

Write-Output "[FRAMEWORK_IOS_PLAYER_SMOKE_READY] device=$DeviceId bundle=$bundleIdentifier $manifestIdentity log=$deviceLogPath"

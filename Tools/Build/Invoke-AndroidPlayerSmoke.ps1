[CmdletBinding()]
param(
    [string]$ApkPath = (Join-Path $PSScriptRoot '..\..\Builds\Development\Android\TGFFramework.apk'),

    [string]$ExpectedManifestPath = (Join-Path $PSScriptRoot '..\..\Assets\StreamingAssets\tgf\BuildManifest.json'),

    [string]$DeviceSerial = '',

    [switch]$RequireDeviceSmoke,

    [switch]$CleanInstall,

    [string]$PackageName = 'com.tgf.framework',

    [string]$AdbPath = 'adb',

    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [ValidateRange(10, 600)]
    [int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Invoke-AdbCommand {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,

        [Parameter(Mandatory = $true)]
        [string]$Purpose
    )

    $outputLines = @(& $script:ResolvedAdbPath @Arguments 2>&1 | ForEach-Object { $_.ToString() })
    $exitCode = $LASTEXITCODE
    $outputText = $outputLines -join [Environment]::NewLine
    if ($exitCode -ne 0) {
        throw "$Purpose 失败，ADB 退出码为 $exitCode。输出：$outputText"
    }

    return $outputText
}

function Get-AndroidPackageProcessIds {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Device,

        [Parameter(Mandatory = $true)]
        [string]$ApplicationId,

        [scriptblock]$CommandRunner
    )

    if ($null -eq $CommandRunner) {
        $CommandRunner = {
            param(
                [Parameter(Mandatory = $true)]
                [string[]]$Arguments
            )

            $outputLines = @(& $script:ResolvedAdbPath @Arguments 2>&1 |
                ForEach-Object { $_.ToString().Trim() } |
                Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            [pscustomobject]@{
                ExitCode = $LASTEXITCODE
                OutputLines = $outputLines
            }
        }
    }

    $pidResult = & $CommandRunner -Arguments @(
        '-s',
        $Device,
        'shell',
        'pidof',
        $ApplicationId)
    $pidLines = @($pidResult.OutputLines |
        ForEach-Object { $_.ToString().Trim() } |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    if ([int]$pidResult.ExitCode -ne 0) {
        $stateResult = & $CommandRunner -Arguments @('-s', $Device, 'get-state')
        $stateLines = @($stateResult.OutputLines |
            ForEach-Object { $_.ToString().Trim() } |
            Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
        if ([int]$stateResult.ExitCode -ne 0 -or
            $stateLines.Count -ne 1 -or
            $stateLines[0] -ne 'device') {
            $stateText = $stateLines -join [Environment]::NewLine
            throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] 查询 $ApplicationId 进程时设备 $Device 已离线或 ADB 传输失败。设备状态输出：$stateText"
        }

        if ([int]$pidResult.ExitCode -ne 1 -or $pidLines.Count -gt 0) {
            $pidText = $pidLines -join [Environment]::NewLine
            throw "查询 $ApplicationId 进程失败，ADB 退出码为 $($pidResult.ExitCode)。输出：$pidText"
        }

        return @()
    }

    if ($pidLines.Count -eq 0) {
        throw "查询 $ApplicationId 进程返回成功但没有 PID 内容。"
    }

    $pidTokens = @(($pidLines -join ' ') -split '\s+' |
        Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $invalidTokens = @($pidTokens | Where-Object { $_ -notmatch '^\d+$' })
    if ($invalidTokens.Count -gt 0) {
        throw "查询 $ApplicationId 进程返回了非 PID 内容：$($invalidTokens -join ',')。"
    }

    return @($pidTokens | Select-Object -Unique)
}

function Resolve-AdbExecutable {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ConfiguredPath,

        [Parameter(Mandatory = $true)]
        [string]$UnityVersion
    )

    if (-not [string]::Equals($ConfiguredPath, 'adb', [StringComparison]::OrdinalIgnoreCase)) {
        $explicitCommand = Get-Command `
            -Name $ConfiguredPath `
            -CommandType Application `
            -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $explicitCommand) {
            throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] 显式 adb 不存在：$ConfiguredPath。"
        }

        return $explicitCommand.Source
    }

    $unityCommand = Get-Command -Name 'unity' -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $unityCommand) {
        throw '[FRAMEWORK_ANDROID_SMOKE_BLOCKED] 未找到锁定的 Unity CLI，无法解析当前 Editor Android SDK。'
    }

    $editorPathText = @(& $unityCommand.Source `
            'editors' `
            'path' `
            $UnityVersion `
            '--non-interactive' `
            '--format' `
            'json' 2>&1 |
            ForEach-Object { $_.ToString() }) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0) {
        throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] Unity CLI 无法解析 Editor $UnityVersion 安装路径。输出：$editorPathText"
    }

    try {
        $editorPathResult = $editorPathText | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] Unity CLI 返回的 Editor 路径 JSON 无法解析：$($_.Exception.Message)"
    }

    if (-not $editorPathResult.success -or
        [string]::IsNullOrWhiteSpace([string]$editorPathResult.data.path)) {
        throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] Unity CLI 没有返回 Editor $UnityVersion 安装路径。"
    }

    $editorRoot = [IO.Path]::GetFullPath([string]$editorPathResult.data.path)
    $candidatePaths = @(
        (Join-Path $editorRoot 'Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe'),
        (Join-Path $editorRoot 'Editor/Data/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb'),
        (Join-Path $editorRoot 'Unity.app/Contents/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb'),
        (Join-Path $editorRoot 'Editor/Unity.app/Contents/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb'))
    foreach ($candidatePath in $candidatePaths) {
        if (Test-Path -LiteralPath $candidatePath -PathType Leaf) {
            return (Resolve-Path -LiteralPath $candidatePath).Path
        }
    }

    throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] Unity $UnityVersion 没有安装带 SDK Platform-Tools 的 Android 模块。"
}

function Read-EmbeddedBuildManifest {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ArchivePath
    )

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($ArchivePath)
    try {
        foreach ($requiredEntry in @(
                'AndroidManifest.xml',
                'classes.dex',
                'lib/arm64-v8a/libil2cpp.so',
                'lib/arm64-v8a/libunity.so')) {
            $entry = $archive.GetEntry($requiredEntry)
            if ($null -eq $entry -or $entry.Length -le 0) {
                throw "Android APK 缺少非空必需条目：$requiredEntry。"
            }
        }

        $il2CppEntries = @($archive.Entries | Where-Object {
                $_.FullName.Replace('\', '/') -match '^lib/(?<abi>[^/]+)/libil2cpp\.so$' -and
                $_.Length -gt 0
            })
        $abis = @($il2CppEntries | ForEach-Object {
                [Regex]::Match(
                    $_.FullName.Replace('\', '/'),
                    '^lib/(?<abi>[^/]+)/libil2cpp\.so$').Groups['abi'].Value
            } | Sort-Object -Unique)
        if ($abis.Count -ne 1 -or $abis[0] -ne 'arm64-v8a') {
            throw "Android APK 必须严格保持项目锁定的单一 ARM64 ABI，实际为：$($abis -join ',')。"
        }

        $matches = @($archive.Entries | Where-Object {
                $entryPath = $_.FullName.Replace('\', '/')
                $entryPath.StartsWith('assets/', [StringComparison]::OrdinalIgnoreCase) -and
                $entryPath.EndsWith('/tgf/BuildManifest.json', [StringComparison]::OrdinalIgnoreCase)
            })
        if ($matches.Count -ne 1) {
            throw "Android APK 必须内置唯一 tgf/BuildManifest.json，实际数量为 $($matches.Count)。"
        }

        $stream = $matches[0].Open()
        $reader = [IO.StreamReader]::new($stream, [Text.Encoding]::UTF8, $true)
        try {
            $json = $reader.ReadToEnd()
        }
        finally {
            $reader.Dispose()
            $stream.Dispose()
        }
    }
    finally {
        $archive.Dispose()
    }

    if ([string]::IsNullOrWhiteSpace($json)) {
        throw 'Android APK 内置 BuildManifest.json 为空。'
    }

    try {
        $manifest = $json | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "Android APK 内置 BuildManifest.json 无法解析：$($_.Exception.Message)"
    }

    foreach ($requiredField in @(
            'profileId',
            'target',
            'unityVersion',
            'buildNumber',
            'sourceRevision',
            'manifestSha256')) {
        if ($manifest.PSObject.Properties.Name -notcontains $requiredField -or
            [string]::IsNullOrWhiteSpace([string]$manifest.$requiredField)) {
            throw "Android APK 内置 BuildManifest.json 缺少 $requiredField。"
        }
    }

    if ([string]$manifest.target -ne 'Android') {
        throw "Android APK 内置 BuildManifest target 必须是 Android，实际为 $($manifest.target)。"
    }

    if ([string]$manifest.manifestSha256 -notmatch '^[0-9a-f]{64}$') {
        throw 'Android APK 内置 BuildManifest manifestSha256 格式无效。'
    }

    return $manifest
}

function Assert-NoTgfStructuredFailure {
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$LogText,

        [Parameter(Mandatory = $true)]
        [string]$LogPath
    )

    $structuredFailurePatterns = @(
        '^[\t ]*\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)',
        '^[\t ]*\d{2}-\d{2}[\t ]+\d{2}:\d{2}:\d{2}\.\d{3,6}[\t ]+\d+[\t ]+\d+[\t ]+[VDIWEFS][\t ]+Unity[\t ]*:[\t ]*\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)')
    foreach ($structuredFailurePattern in $structuredFailurePatterns) {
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
                "Android Player 日志第 $lineNumber 行包含 TGF 结构化 Error/Fatal/Critical 事件，请检查：$LogPath。"
            throw $failureMessage
        }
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
        throw "Android Player 记录了启动或冒烟失败标记，请检查：$LogPath。"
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
            throw "Android Player 日志中的 $marker 必须恰好出现一次，实际为 $markerCount 次，请检查：$LogPath。"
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
        throw "Android 目标进程日志没有携带 APK 内置 BuildManifest 身份，请检查：$LogPath。"
    }

    if ($messagePackAotIndex -le $identityIndex) {
        throw "Android MessagePack IL2CPP AOT 就绪标记没有出现在本轮 BuildManifest 身份之后，请检查：$LogPath。"
    }

    if ($fullReadyIndex -le $messagePackAotIndex) {
        throw "Android 完整就绪标记没有出现在 MessagePack IL2CPP AOT 就绪之后，请检查：$LogPath。"
    }

    if ($shutdownReadyIndex -le $fullReadyIndex) {
        throw "Android 安全关闭标记没有出现在完整就绪之后，请检查：$LogPath。"
    }
}

function Assert-ExpectedManifestIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [object]$EmbeddedManifest,

        [Parameter(Mandatory = $true)]
        [string]$ManifestPath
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
    $embeddedFields = @($EmbeddedManifest.PSObject.Properties.Name | Sort-Object)
    if ([string]::Join('|', $expectedFields) -ne [string]::Join('|', $embeddedFields)) {
        throw 'Android APK 内置 BuildManifest 与本轮预期清单的字段集合不一致。'
    }

    foreach ($field in $expectedFields) {
        if ([string]$expectedManifest.$field -ne [string]$EmbeddedManifest.$field) {
            throw "Android APK 内置 BuildManifest 的 $field 与本轮预期身份不一致。"
        }
    }
}

if (-not [string]::IsNullOrWhiteSpace($DeviceSerial) -and
    $DeviceSerial -notmatch '^[A-Za-z0-9._:-]+$') {
    throw 'ADB 设备序列号包含不受支持的字符；必须显式传入 adb devices 显示的精确序列号。'
}

if ($PackageName -notmatch '^[A-Za-z][A-Za-z0-9_]*(\.[A-Za-z][A-Za-z0-9_]*)+$') {
    throw "Android 包名格式无效：$PackageName。"
}

if (-not (Test-Path -LiteralPath $ApkPath -PathType Leaf)) {
    throw '未找到 Android APK，请先构建 development-android 或显式传入 -ApkPath。AAB 不能直接用于设备冒烟。'
}

$resolvedApkPath = (Resolve-Path -LiteralPath $ApkPath).Path
if (-not $resolvedApkPath.EndsWith('.apk', [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Android 冒烟只接受可直接安装的 APK：$resolvedApkPath。"
}

$embeddedManifest = Read-EmbeddedBuildManifest -ArchivePath $resolvedApkPath
Assert-ExpectedManifestIdentity `
    -EmbeddedManifest $embeddedManifest `
    -ManifestPath $ExpectedManifestPath
$manifestIdentity = "profile=$($embeddedManifest.profileId) build=$($embeddedManifest.buildNumber) manifestSha256=$($embeddedManifest.manifestSha256)"

if ([string]::IsNullOrWhiteSpace($DeviceSerial)) {
    if ($RequireDeviceSmoke) {
        throw '[FRAMEWORK_ANDROID_SMOKE_BLOCKED] 已要求真实设备冒烟，但未显式传入 -DeviceSerial。'
    }

    Write-Output "[FRAMEWORK_ANDROID_APK_BUILD_ONLY_READY] apk=$resolvedApkPath $manifestIdentity reason=未请求真实设备冒烟"
    return
}

$resolvedProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
$script:ResolvedAdbPath = Resolve-AdbExecutable `
    -ConfiguredPath $AdbPath `
    -UnityVersion ([string]$embeddedManifest.unityVersion)
$adbVersion = Invoke-AdbCommand -Arguments @('version') -Purpose '读取 ADB 版本'
$logcatHelp = Invoke-AdbCommand `
    -Arguments @('-s', $DeviceSerial, 'logcat', '--help') `
    -Purpose '核验 Logcat 进程过滤能力'
if ($logcatHelp -notmatch '(?m)--pid(?:=|\s)') {
    throw '[FRAMEWORK_ANDROID_SMOKE_BLOCKED] 当前设备 Logcat 不支持 --pid，禁止降级为采集全设备日志。'
}

$deviceOutput = Invoke-AdbCommand -Arguments @('devices', '-l') -Purpose '枚举 ADB 设备'
$escapedSerial = [Regex]::Escape($DeviceSerial)
$deviceMatch = [Regex]::Match(
    $deviceOutput,
    "(?m)^$escapedSerial\s+(?<state>\S+)(?:\s+.*)?$")
if (-not $deviceMatch.Success) {
    throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] 未发现指定设备 $DeviceSerial。当前 adb devices -l 输出：$deviceOutput"
}

$deviceState = $deviceMatch.Groups['state'].Value
if ($deviceState -ne 'device') {
    throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] 设备 $DeviceSerial 状态为 $deviceState，必须是已授权且在线的 device。"
}

$existingPackageLines = @(& $script:ResolvedAdbPath `
        '-s' `
        $DeviceSerial `
        'shell' `
        'pm' `
        'path' `
        $PackageName 2>$null | ForEach-Object { $_.ToString() })
$packageAlreadyInstalled = $LASTEXITCODE -eq 0 -and
    ($existingPackageLines -join [Environment]::NewLine) -match '(?m)^package:'
$installMode = if ($packageAlreadyInstalled -and $CleanInstall) {
    $uninstallOutput = Invoke-AdbCommand `
        -Arguments @('-s', $DeviceSerial, 'uninstall', $PackageName) `
        -Purpose '卸载既有 Android 测试包并清除旧数据'
    if ($uninstallOutput -notmatch '(?m)^Success\s*$') {
        throw "ADB 卸载命令退出成功但缺少 Success 标记。输出：$uninstallOutput"
    }

    'clean-reinstall'
}
elseif ($packageAlreadyInstalled) {
    'replace-preserve-data'
}
else {
    'new-install'
}

$installArguments = @('-s', $DeviceSerial, 'install', '-t')
if ($packageAlreadyInstalled -and -not $CleanInstall) {
    $installArguments += @('-r', '-d')
}
$installArguments += $resolvedApkPath
$installOutput = Invoke-AdbCommand `
    -Arguments $installArguments `
    -Purpose '安装 Android APK'
if ($installOutput -notmatch '(?m)^Success\s*$') {
    throw "ADB 安装命令退出成功但缺少 Success 标记。输出：$installOutput"
}

$packagePath = Invoke-AdbCommand `
    -Arguments @('-s', $DeviceSerial, 'shell', 'pm', 'path', $PackageName) `
    -Purpose '确认已安装包'
if ($packagePath -notmatch "(?m)^package:") {
    throw "设备未返回 $PackageName 的安装路径。输出：$packagePath"
}

$resolveOutput = Invoke-AdbCommand `
    -Arguments @(
        '-s',
        $DeviceSerial,
        'shell',
        'cmd',
        'package',
        'resolve-activity',
        '--brief',
        '-a',
        'android.intent.action.MAIN',
        '-c',
        'android.intent.category.LAUNCHER',
        $PackageName) `
    -Purpose '解析 Android 启动 Activity'

$componentPattern = "(?m)^\s*(?<component>$([Regex]::Escape($PackageName))/[A-Za-z0-9_.$]+)\s*$"
$componentMatches = [Regex]::Matches($resolveOutput, $componentPattern)
if ($componentMatches.Count -eq 0) {
    throw "无法从已安装包解析唯一启动 Activity。输出：$resolveOutput"
}

$activityComponent = $componentMatches[$componentMatches.Count - 1].Groups['component'].Value
$safeSerial = $DeviceSerial -replace '[^A-Za-z0-9._-]', '_'
$logDirectory = Join-Path $resolvedProjectPath 'Logs\PlayerSmoke'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$timestamp = "$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))-$PID"
$logPath = Join-Path $logDirectory "android-$safeSerial-$timestamp.log"
$logErrorPath = Join-Path $logDirectory "android-$safeSerial-$timestamp.stderr.log"

Invoke-AdbCommand `
    -Arguments @('-s', $DeviceSerial, 'logcat', '-c') `
    -Purpose '清理指定设备本轮之前的 Logcat 缓冲'

$startOutput = Invoke-AdbCommand `
    -Arguments @(
        '-s',
        $DeviceSerial,
        'shell',
        'am',
        'start',
        '-S',
        '-W',
        '-n',
        $activityComponent,
        '-e',
        'unity',
        '-framework-smoke') `
    -Purpose '启动 Android Player'
if ($startOutput -match '(?im)^\s*(Error|Exception):') {
    throw "Android Activity Manager 报告启动失败。输出：$startOutput"
}

$playerPid = ''
$pidDeadline = [DateTime]::UtcNow.AddSeconds([Math]::Min(15, $TimeoutSeconds))
while ([DateTime]::UtcNow -lt $pidDeadline) {
    $pids = @(Get-AndroidPackageProcessIds `
            -Device $DeviceSerial `
            -ApplicationId $PackageName)
    if ($pids.Count -gt 0) {
        if ($pids.Count -ne 1) {
            throw "无法为 $PackageName 确定唯一目标进程 PID，实际为：$($pids -join ',')。"
        }

        $playerPid = $pids[0]
        break
    }

    Start-Sleep -Milliseconds 100
}

if ([string]::IsNullOrWhiteSpace($playerPid)) {
    $diagnosticOutput = "Activity Manager 启动输出：$([Environment]::NewLine)$startOutput"
    [IO.File]::WriteAllText($logPath, $diagnosticOutput, [Text.UTF8Encoding]::new($false))
    throw "Android Activity 已启动但未在十五秒内获得 $PackageName 的唯一 PID，请检查诊断日志：$logPath。"
}

$logcatArguments = @(
    '-s',
    $DeviceSerial,
    'logcat',
    "--pid=$playerPid",
    '-T',
    '10000',
    '-v',
    'threadtime',
    'Unity:V',
    'AndroidRuntime:E',
    'DEBUG:F',
    'libc:F',
    '*:S')

$startParameters = @{
    FilePath = $script:ResolvedAdbPath
    ArgumentList = $logcatArguments
    PassThru = $true
    RedirectStandardOutput = $logPath
    RedirectStandardError = $logErrorPath
}
if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows)) {
    $startParameters['WindowStyle'] = 'Hidden'
}
else {
    $startParameters['NoNewWindow'] = $true
}

$logcatProcess = Start-Process @startParameters
$shutdownReadyObserved = $false
$playerExited = $false
try {
    Start-Sleep -Milliseconds 300
    if ($logcatProcess.HasExited) {
        $logcatError = if (Test-Path -LiteralPath $logErrorPath) {
            Get-Content -LiteralPath $logErrorPath -Raw
        }
        else {
            ''
        }

        throw "Logcat 采集进程提前退出。输出：$logcatError"
    }

    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $deadline) {
        $logText = if (Test-Path -LiteralPath $logPath -PathType Leaf) {
            [string](Get-Content -LiteralPath $logPath -Raw -ErrorAction SilentlyContinue)
        }
        else {
            ''
        }

        if ($logText -match '\[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED\]|\[FRAMEWORK_SMOKE_FAILED\]|FATAL EXCEPTION|Fatal signal') {
            throw "Android Player 记录了明确失败标记，请检查：$logPath。"
        }

        Assert-NoTgfStructuredFailure -LogText $logText -LogPath $logPath

        if ($logText -match '\[FRAMEWORK_SMOKE_SHUTDOWN_READY\]') {
            Assert-SmokeIdentitySequence `
                -LogText $logText `
                -Manifest $embeddedManifest `
                -LogPath $logPath
            $shutdownReadyObserved = $true
            $currentPids = @(Get-AndroidPackageProcessIds `
                    -Device $DeviceSerial `
                    -ApplicationId $PackageName)
            if ($currentPids.Count -eq 0) {
                # 为 ADB 重定向缓冲和进程退出后的最后日志保留稳定窗口。
                Start-Sleep -Milliseconds 1000

                if ($logcatProcess.HasExited) {
                    throw "Logcat 采集进程在安全关闭稳定窗口内退出，请检查：$logErrorPath。"
                }

                $stableDeviceState = Invoke-AdbCommand `
                    -Arguments @('-s', $DeviceSerial, 'get-state') `
                    -Purpose '复核 Android 安全关闭后的设备在线状态'
                if ($stableDeviceState.Trim() -ne 'device') {
                    throw "Android 安全关闭稳定窗口结束后设备状态不是 device：$stableDeviceState。"
                }

                $stablePids = @(Get-AndroidPackageProcessIds `
                        -Device $DeviceSerial `
                        -ApplicationId $PackageName)
                if ($stablePids.Count -gt 0) {
                    throw "Android Player 在安全关闭稳定窗口内重新出现，原 PID=$playerPid，当前=$($stablePids -join ',')。"
                }

                $stableLogcatError = if (Test-Path -LiteralPath $logErrorPath -PathType Leaf) {
                    [string](Get-Content -LiteralPath $logErrorPath -Raw -ErrorAction SilentlyContinue)
                }
                else {
                    ''
                }
                if (-not [string]::IsNullOrWhiteSpace($stableLogcatError)) {
                    throw "Logcat 在安全关闭稳定窗口内报告错误：$stableLogcatError"
                }

                $playerExited = $true
                break
            }

            if ($currentPids.Count -ne 1 -or $currentPids[0] -ne $playerPid) {
                throw "Android Player 在安全关闭后出现进程重启或 PID 漂移，原 PID=$playerPid，当前=$($currentPids -join ',')。"
            }
        }

        if ($logcatProcess.HasExited) {
            throw "Logcat 采集进程在冒烟完成前退出，请检查：$logErrorPath。"
        }

        Start-Sleep -Milliseconds 250
    }
}
finally {
    if (-not $logcatProcess.HasExited) {
        Stop-Process -Id $logcatProcess.Id -Force -ErrorAction SilentlyContinue
        try {
            $logcatProcess.WaitForExit(5000) | Out-Null
        }
        catch {
            # 进程可能在状态检查与等待之间自然结束，不影响已写出的本轮证据。
        }
    }

    $logcatProcess.Dispose()
}

if (-not $shutdownReadyObserved -or -not $playerExited) {
    throw "[FRAMEWORK_ANDROID_SMOKE_BLOCKED] Android 设备在 $TimeoutSeconds 秒内未同时完成安全关闭标记与目标进程退出，请检查：$logPath。"
}

$finalLogText = [string](Get-Content -LiteralPath $logPath -Raw)
if ($finalLogText -match '\[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED\]|\[FRAMEWORK_SMOKE_FAILED\]|FATAL EXCEPTION|Fatal signal') {
    throw "Android Player 最终日志包含明确失败或崩溃证据，请检查：$logPath。"
}
Assert-SmokeIdentitySequence `
    -LogText $finalLogText `
    -Manifest $embeddedManifest `
    -LogPath $logPath

$adbVersionText = ($adbVersion -replace '\s+', ' ').Trim()
Write-Output "[FRAMEWORK_ANDROID_PLAYER_SMOKE_READY] serial=$DeviceSerial pid=$playerPid activity=$activityComponent installMode=$installMode adb=$adbVersionText $manifestIdentity log=$logPath"

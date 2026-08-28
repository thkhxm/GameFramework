[CmdletBinding()]
param(
    [string]$BuildPath = (Join-Path $PSScriptRoot '..\..\Builds\Release\WebGL'),

    [string]$ExpectedManifestPath = (Join-Path $PSScriptRoot '..\..\Assets\StreamingAssets\tgf\BuildManifest.json'),

    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [string]$NodePath = 'node',

    [string]$PlaywrightModulePath = '',

    [ValidateRange(0, 65535)]
    [int]$Port = 0,

    [ValidateRange(10, 600)]
    [int]$TimeoutSeconds = 180
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Read-WebGlBuildManifest {
    param(
        [Parameter(Mandatory = $true)]
        [string]$RootPath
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
        throw "WebGL 产物必须包含唯一 tgf/BuildManifest.json，实际数量为 $($matches.Count)。"
    }

    try {
        $manifest = Get-Content -LiteralPath $matches[0].FullName -Raw |
            ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "WebGL 产物 BuildManifest.json 无法解析：$($_.Exception.Message)"
    }

    foreach ($requiredField in @(
            'profileId',
            'target',
            'buildNumber',
            'sourceRevision',
            'manifestSha256')) {
        if ($manifest.PSObject.Properties.Name -notcontains $requiredField -or
            [string]::IsNullOrWhiteSpace([string]$manifest.$requiredField)) {
            throw "WebGL 产物 BuildManifest.json 缺少 $requiredField。"
        }
    }

    if ([string]$manifest.target -ne 'WebGl') {
        throw "WebGL 产物 BuildManifest target 必须是 WebGl，实际为 $($manifest.target)。"
    }

    if ([string]$manifest.manifestSha256 -notmatch '^[0-9a-f]{64}$') {
        throw 'WebGL 产物 BuildManifest manifestSha256 格式无效。'
    }

    return $manifest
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
        throw "WebGL Player 记录了启动或冒烟失败标记，请检查：$LogPath。"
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
            throw "WebGL Player 日志中的 $marker 必须恰好出现一次，实际为 $markerCount 次，请检查：$LogPath。"
        }
    }

    $structuredFailurePattern =
        '^(?:[\t ]*\[浏览器控制台:[^\]\r\n]+\][\t ]+)?[\t ]*\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)'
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
            "WebGL 浏览器日志第 $lineNumber 行包含 TGF 结构化 Error/Fatal/Critical 事件，请检查：$LogPath。"
        throw $failureMessage
    }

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
        throw "WebGL 浏览器日志没有携带产物 BuildManifest 身份，请检查：$LogPath。"
    }

    if ($messagePackAotIndex -le $identityIndex) {
        throw "WebGL MessagePack IL2CPP AOT 就绪标记没有出现在本轮 BuildManifest 身份之后，请检查：$LogPath。"
    }

    if ($fullReadyIndex -le $messagePackAotIndex) {
        throw "WebGL 完整就绪标记没有出现在 MessagePack IL2CPP AOT 就绪之后，请检查：$LogPath。"
    }
    if ($shutdownReadyIndex -le $fullReadyIndex) {
        throw "WebGL 安全关闭标记没有出现在完整就绪之后，请检查：$LogPath。"
    }
}

function Assert-ExpectedManifestIdentity {
    param(
        [Parameter(Mandatory = $true)]
        [object]$BuildManifest,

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
    $buildFields = @($BuildManifest.PSObject.Properties.Name | Sort-Object)
    if ([string]::Join('|', $expectedFields) -ne [string]::Join('|', $buildFields)) {
        throw 'WebGL 产物 BuildManifest 与本轮预期清单的字段集合不一致。'
    }

    foreach ($field in $expectedFields) {
        if ([string]$expectedManifest.$field -ne [string]$BuildManifest.$field) {
            throw "WebGL 产物 BuildManifest 的 $field 与本轮预期身份不一致。"
        }
    }
}

if (-not (Test-Path -LiteralPath $BuildPath -PathType Container)) {
    throw '未找到 WebGL 构建目录，请先执行 webgl-minigame 或显式传入 -BuildPath。'
}

$resolvedBuildPath = (Resolve-Path -LiteralPath $BuildPath).Path
$buildManifest = Read-WebGlBuildManifest -RootPath $resolvedBuildPath
Assert-ExpectedManifestIdentity `
    -BuildManifest $buildManifest `
    -ManifestPath $ExpectedManifestPath
$manifestIdentity = "profile=$($buildManifest.profileId) build=$($buildManifest.buildNumber) manifestSha256=$($buildManifest.manifestSha256)"
$indexPath = Join-Path $resolvedBuildPath 'index.html'
if (-not (Test-Path -LiteralPath $indexPath -PathType Leaf)) {
    throw "WebGL 构建缺少 index.html：$resolvedBuildPath。"
}

$indexText = Get-Content -LiteralPath $indexPath -Raw
if ($indexText -notmatch 'arguments\s*:\s*\[') {
    throw 'WebGL index.html 缺少 Unity 6.5 config.arguments，无法向 Player 传入 -framework-smoke；禁止降级为普通页面加载。'
}

$resolvedProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
$nodeCommand = Get-Command -Name $NodePath -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($null -eq $nodeCommand) {
    throw "[FRAMEWORK_WEBGL_SMOKE_BLOCKED] 未找到 Node.js：$NodePath。浏览器自动化不会降级为仅检查 HTML。"
}

if (-not [string]::IsNullOrWhiteSpace($PlaywrightModulePath)) {
    if (-not (Test-Path -LiteralPath $PlaywrightModulePath -PathType Container)) {
        throw "显式 Playwright 模块目录不存在：$PlaywrightModulePath。"
    }

    $PlaywrightModulePath = (Resolve-Path -LiteralPath $PlaywrightModulePath).Path
}
else {
    $localPlaywrightPath = Join-Path $PSScriptRoot 'WebGLSmoke\node_modules\playwright'
    if (Test-Path -LiteralPath $localPlaywrightPath -PathType Container) {
        $PlaywrightModulePath = (Resolve-Path -LiteralPath $localPlaywrightPath).Path
    }
}

if ($Port -eq 0) {
    $portProbe = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    try {
        $portProbe.Start()
        $Port = ([Net.IPEndPoint]$portProbe.LocalEndpoint).Port
    }
    finally {
        $portProbe.Stop()
    }
}

$logDirectory = Join-Path $resolvedProjectPath 'Logs\PlayerSmoke'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$timestamp = "$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))-$PID"
$serverLogPath = Join-Path $logDirectory "webgl-server-$timestamp.log"
$serverErrorPath = Join-Path $logDirectory "webgl-server-$timestamp.stderr.log"
$browserLogPath = Join-Path $logDirectory "webgl-browser-$timestamp.log"
$serverScriptPath = Join-Path $PSScriptRoot 'Start-WebGLSmokeServer.ps1'
$browserScriptPath = Join-Path $PSScriptRoot 'Run-WebGLSmoke.cjs'
if (-not (Test-Path -LiteralPath $serverScriptPath -PathType Leaf) -or
    -not (Test-Path -LiteralPath $browserScriptPath -PathType Leaf)) {
    throw 'WebGL 冒烟辅助脚本不完整。'
}

$hostExecutable = (Get-Process -Id $PID).Path
$quotedServerScriptPath = '"' + $serverScriptPath.Replace('"', '\"') + '"'
$quotedBuildPath = '"' + $resolvedBuildPath.Replace('"', '\"') + '"'
$serverArguments = @(
    '-NoLogo',
    '-NoProfile',
    '-NonInteractive',
    '-File',
    $quotedServerScriptPath,
    '-RootPath',
    $quotedBuildPath,
    '-Port',
    $Port.ToString(),
    '-InjectFrameworkSmokeArgument')
$serverStartParameters = @{
    FilePath = $hostExecutable
    ArgumentList = $serverArguments
    PassThru = $true
    RedirectStandardOutput = $serverLogPath
    RedirectStandardError = $serverErrorPath
}
if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows)) {
    $serverStartParameters['WindowStyle'] = 'Hidden'
}
else {
    $serverStartParameters['NoNewWindow'] = $true
}

$serverProcess = Start-Process @serverStartParameters
$url = "http://127.0.0.1:$Port/"
try {
    $serverReady = $false
    $serverDeadline = [DateTime]::UtcNow.AddSeconds(10)
    while ([DateTime]::UtcNow -lt $serverDeadline) {
        if ($serverProcess.HasExited) {
            $serverError = if (Test-Path -LiteralPath $serverErrorPath) {
                Get-Content -LiteralPath $serverErrorPath -Raw
            }
            else {
                ''
            }

            throw "WebGL 本地 HTTP 服务提前退出。输出：$serverError"
        }

        try {
            $response = Invoke-WebRequest -Uri $url -TimeoutSec 2 -UseBasicParsing
            if ($response.StatusCode -eq 200 -and $response.Content -match '<html|<!DOCTYPE') {
                $serverReady = $true
                break
            }
        }
        catch {
            # 服务启动需要极短时间，继续在十秒门限内探测。
        }

        Start-Sleep -Milliseconds 150
    }

    if (-not $serverReady) {
        throw "WebGL 本地 HTTP 服务在十秒内未就绪，请检查：$serverErrorPath。"
    }

    $browserArguments = @(
        $browserScriptPath,
        '--url',
        $url,
        '--timeout-ms',
        ($TimeoutSeconds * 1000).ToString(),
        '--profile-id',
        [string]$buildManifest.profileId,
        '--target',
        [string]$buildManifest.target,
        '--build-number',
        [string]$buildManifest.buildNumber,
        '--source-revision',
        [string]$buildManifest.sourceRevision,
        '--manifest-sha256',
        [string]$buildManifest.manifestSha256)
    if (-not [string]::IsNullOrWhiteSpace($PlaywrightModulePath)) {
        $browserArguments += @('--module-path', $PlaywrightModulePath)
    }

    $browserOutput = @(& $nodeCommand.Source @browserArguments 2>&1 |
        Tee-Object -FilePath $browserLogPath |
        ForEach-Object { $_.ToString() })
    $browserExitCode = $LASTEXITCODE
    $browserText = $browserOutput -join [Environment]::NewLine
    if ($browserExitCode -eq 3) {
        throw "[FRAMEWORK_WEBGL_SMOKE_BLOCKED] Playwright 或其配套浏览器不可用。输出：$browserText"
    }

    if ($browserExitCode -ne 0) {
        throw "WebGL 浏览器冒烟失败，退出码为 $browserExitCode，请检查：$browserLogPath。"
    }

    if ($browserText -match '\[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED\]|\[FRAMEWORK_SMOKE_FAILED\]') {
        throw "浏览器命令退出成功但日志包含启动或冒烟失败标记，请检查：$browserLogPath。"
    }

    if ($browserText -notmatch '\[FRAMEWORK_SMOKE_FULL_READY\]' -or
        $browserText -notmatch '\[FRAMEWORK_SMOKE_SHUTDOWN_READY\]' -or
        $browserText -notmatch '\[FRAMEWORK_WEBGL_PLAYER_SMOKE_READY\]') {
        throw "浏览器命令退出成功但缺少完整就绪、安全关闭或浏览器成功标记，请检查：$browserLogPath。"
    }

    Assert-SmokeIdentitySequence `
        -LogText $browserText `
        -Manifest $buildManifest `
        -LogPath $browserLogPath
}
finally {
    if (-not $serverProcess.HasExited) {
        Stop-Process -Id $serverProcess.Id -Force -ErrorAction SilentlyContinue
        try {
            $serverProcess.WaitForExit(5000) | Out-Null
        }
        catch {
            # 服务可能在状态检查与等待之间自然结束，不影响已完成的浏览器证据。
        }
    }

    $serverProcess.Dispose()
}

Write-Output "[FRAMEWORK_WEBGL_PLAYER_SMOKE_READY] url=$url $manifestIdentity log=$browserLogPath"

[CmdletBinding()]
param(
    [string]$PlayerPath = (Join-Path $PSScriptRoot '..\..\Builds\Development\Windows\TGFFramework.exe'),

    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [switch]$RequireDotweenAot,

    [ValidateRange(10, 600)]
    [int]$TimeoutSeconds = 120
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert-SmokeIdentitySequence {
    param(
        [Parameter(Mandatory = $true)]
        [string]$LogText,

        [Parameter(Mandatory = $true)]
        [object]$Manifest,

        [Parameter(Mandatory = $true)]
        [string]$LogPath,

        [bool]$RequireDotween
    )

    if ($LogText.Contains('[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]', [StringComparison]::Ordinal) -or
        $LogText.Contains('[FRAMEWORK_SMOKE_FAILED]', [StringComparison]::Ordinal)) {
        throw "Windows Player 记录了启动或冒烟失败标记，请检查：$LogPath。"
    }

    $requiredMarkers = @('[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]')
    if ($RequireDotween) {
        $requiredMarkers += '[FRAMEWORK_DOTWEEN_AOT_READY]'
    }
    $requiredMarkers += @(
        '[FRAMEWORK_SMOKE_FULL_READY]',
        '[FRAMEWORK_SMOKE_SHUTDOWN_READY]')
    foreach ($marker in $requiredMarkers) {
        $markerCount = [regex]::Matches(
            $LogText,
            [regex]::Escape($marker),
            [System.Text.RegularExpressions.RegexOptions]::CultureInvariant).Count
        if ($markerCount -ne 1) {
            throw "Windows Player 日志中的 $marker 必须恰好出现一次，实际为 $markerCount 次，请检查：$LogPath。"
        }
    }

    $structuredFailurePattern = '^[\t ]*\[TGF\][\t ]+severity=(?:Error|Fatal|Critical)(?=[\t \r\n]|$)'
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
            "Windows Player 日志第 $lineNumber 行包含 TGF 结构化 Error/Fatal/Critical 事件，请检查：$LogPath。"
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
    $dotweenAotIndex = -1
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

        if ($dotweenAotIndex -lt 0 -and
            $line.Contains('[FRAMEWORK_DOTWEEN_AOT_READY]', [StringComparison]::Ordinal)) {
            $dotweenAotIndex = $index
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
        throw "Windows Player 日志没有携带内嵌 BuildManifest 完整身份，请检查：$LogPath。"
    }
    if ($messagePackAotIndex -le $identityIndex) {
        throw "Windows MessagePack IL2CPP AOT 就绪标记没有出现在 BuildManifest 身份之后，请检查：$LogPath。"
    }
    $aotReadyIndex = $messagePackAotIndex
    if ($RequireDotween) {
        if ($dotweenAotIndex -le $identityIndex) {
            throw "Windows DOTween AOT 就绪标记没有出现在 BuildManifest 身份之后，请检查：$LogPath。"
        }
        $aotReadyIndex = [Math]::Max($messagePackAotIndex, $dotweenAotIndex)
    }
    if ($fullReadyIndex -le $aotReadyIndex) {
        throw "Windows 完整就绪标记没有出现在全部 AOT 就绪标记之后，请检查：$LogPath。"
    }
    if ($shutdownReadyIndex -le $fullReadyIndex) {
        throw "Windows 安全关闭标记没有出现在完整就绪之后，请检查：$LogPath。"
    }
}

if (
    [string]::IsNullOrWhiteSpace($PlayerPath) -or
    -not (Test-Path -LiteralPath $PlayerPath -PathType Leaf)
) {
    throw '未找到 Windows Player，请先执行 development-windows 或显式传入 -PlayerPath。'
}

$resolvedPlayer = (Resolve-Path -LiteralPath $PlayerPath).Path
if (-not $resolvedPlayer.EndsWith('.exe', [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "Windows 冒烟目标必须是 exe：$resolvedPlayer。"
}

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$playerDirectory = Split-Path -Parent $resolvedPlayer
$playerName = [System.IO.Path]::GetFileNameWithoutExtension($resolvedPlayer)
$embeddedManifestPath = Join-Path `
    $playerDirectory `
    "${playerName}_Data\StreamingAssets\tgf\BuildManifest.json"
if (-not (Test-Path -LiteralPath $embeddedManifestPath -PathType Leaf)) {
    throw "Windows Player 缺少内嵌 BuildManifest：$embeddedManifestPath。"
}
$embeddedManifest = Get-Content -LiteralPath $embeddedManifestPath -Raw | ConvertFrom-Json
if ([string]::IsNullOrWhiteSpace([string]$embeddedManifest.manifestSha256)) {
    throw "Windows Player 内嵌 BuildManifest 缺少 manifestSha256：$embeddedManifestPath。"
}
$logDirectory = Join-Path $resolvedProject 'Logs\PlayerSmoke'
New-Item -ItemType Directory -Path $logDirectory -Force | Out-Null
$logPath = Join-Path $logDirectory "windows-player-$([DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))-$PID.log"

$player = Start-Process `
    -FilePath $resolvedPlayer `
    -ArgumentList @('-batchmode', '-nographics', '-framework-smoke', '-logFile', $logPath) `
    -PassThru `
    -WindowStyle Hidden

try {
    if (-not $player.WaitForExit($TimeoutSeconds * 1000)) {
        Stop-Process -Id $player.Id -Force
        throw "Windows Player 冒烟超过 $TimeoutSeconds 秒，已终止精确进程 $($player.Id)。"
    }

    $exitCode = $player.ExitCode
}
finally {
    $player.Dispose()
}

if (-not (Test-Path -LiteralPath $logPath -PathType Leaf)) {
    throw "Player 未写出冒烟日志：$logPath。"
}

if ($exitCode -ne 0) {
    throw "Windows Player 冒烟退出码为 $exitCode，请检查：$logPath。"
}

$logText = Get-Content -LiteralPath $logPath -Raw
if ($logText -match 'Crash!!!|A crash has been intercepted|is corrupted!|\[Position out of bounds!\]|Assertion failed|Fatal Error') {
    throw "Player 日志包含崩溃、损坏或断言证据，请检查：$logPath。"
}
Assert-SmokeIdentitySequence `
    -LogText $logText `
    -Manifest $embeddedManifest `
    -LogPath $logPath `
    -RequireDotween ([bool]$RequireDotweenAot)

Write-Output '[FRAMEWORK_WINDOWS_PLAYER_SMOKE_READY]'

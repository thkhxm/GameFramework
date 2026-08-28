[CmdletBinding()]
param(
    [switch]$Check
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$generatedRoot = Join-Path $repositoryRoot 'Assets\Game\Generated\Network'
$contractsRoot = Join-Path $generatedRoot 'Contracts'
$messageIdsRoot = Join-Path $generatedRoot 'MessageIds'
$errorCodesRoot = Join-Path $generatedRoot 'ErrorCodes'
$codecRoot = Join-Path $generatedRoot 'Codec'
$stagingRoot = Join-Path $PSScriptRoot '.cache\unity-protocol-sync'
$utf8 = [System.Text.UTF8Encoding]::new($false)
$contractsAssemblyGuid = '23032a5140336cf4ca29de4a37a452e1'

function Get-LowerSHA256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Assert-FileMatches([string]$Expected, [string]$Actual, [string]$Label) {
    if (-not (Test-Path -LiteralPath $Actual -PathType Leaf)) {
        throw "Unity 协议同步缺少目标文件：$Actual"
    }

    $expectedBytes = [System.IO.File]::ReadAllBytes($Expected)
    $actualBytes = [System.IO.File]::ReadAllBytes($Actual)
    if (-not [System.Linq.Enumerable]::SequenceEqual[byte]($expectedBytes, $actualBytes)) {
        throw "Unity 协议产物发生漂移：$Label。请运行 Tools/TGF/Sync-TGFUnityProtocol.ps1。"
    }
}

function Sync-File([string]$Source, [string]$Destination, [string]$Label) {
    if ($Check) {
        Assert-FileMatches -Expected $Source -Actual $Destination -Label $Label
        return
    }

    $destinationDirectory = Split-Path -Parent $Destination
    New-Item -ItemType Directory -Path $destinationDirectory -Force | Out-Null
    Copy-Item -LiteralPath $Source -Destination $Destination -Force
}

function Convert-ToGeneratedIdentifier([string]$Name) {
    $normalized = $Name
    if ($normalized.StartsWith('ERROR_CODE_', [System.StringComparison]::Ordinal)) {
        $normalized = $normalized.Substring('ERROR_CODE_'.Length)
    }

    $identifier = [System.Text.StringBuilder]::new()
    foreach ($part in @($normalized.Split('_') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })) {
        $lower = $part.ToLowerInvariant()
        [void]$identifier.Append([char]::ToUpperInvariant($lower[0]))
        if ($lower.Length -gt 1) {
            [void]$identifier.Append($lower.Substring(1))
        }
    }

    if ($identifier.Length -eq 0) {
        throw "协议常量名称无法转换为 C# 标识符：$Name"
    }

    return $identifier.ToString()
}

function Remove-LegacyGeneratedRoot([string]$Path) {
    if (-not (Test-Path -LiteralPath $Path)) {
        return
    }

    $resolved = [System.IO.Path]::GetFullPath($Path)
    $allowed = @(
        [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\Generated')),
        [System.IO.Path]::GetFullPath((Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\ProtocolSource'))
    )
    if ($resolved -notin $allowed) {
        throw "拒绝清理未授权的旧生成目录：$resolved"
    }

    Remove-Item -LiteralPath $resolved -Recurse -Force
    $metaPath = $resolved + '.meta'
    if (Test-Path -LiteralPath $metaPath -PathType Leaf) {
        Remove-Item -LiteralPath $metaPath -Force
    }
}

& (Join-Path $PSScriptRoot 'Export-TGFUnityProtocol.ps1') -OutputDirectory $stagingRoot | Out-Host

$bundleIndex = Join-Path $stagingRoot 'ProtocolBundle.sha256'
$bundleLines = [System.IO.File]::ReadAllLines($bundleIndex)
$expectedNames = @(
    'FrameworkProtocol.cs',
    'ProtocolManifest.json',
    'ProtocolManifest.sha256',
    'framework_protocol.proto',
    'framework_protocol.pb',
    'unity.dependencies.json'
)

if ($bundleLines.Count -ne $expectedNames.Count) {
    throw "ProtocolBundle.sha256 条目数量异常：要求 $($expectedNames.Count)，实际 $($bundleLines.Count)。"
}

for ($index = 0; $index -lt $expectedNames.Count; $index++) {
    $line = $bundleLines[$index]
    if ($line -notmatch '^([0-9a-f]{64})  (.+)$') {
        throw "ProtocolBundle.sha256 第 $($index + 1) 行格式异常。"
    }

    $name = $Matches[2]
    if ($name -ne $expectedNames[$index]) {
        throw "ProtocolBundle.sha256 顺序异常：要求 $($expectedNames[$index])，实际 $name。"
    }

    $artifact = Join-Path $stagingRoot $name
    $actualDigest = Get-LowerSHA256 $artifact
    if ($actualDigest -ne $Matches[1]) {
        throw "ProtocolBundle.sha256 摘要校验失败：$name。"
    }
}

$manifestPath = Join-Path $stagingRoot 'ProtocolManifest.json'
$manifestDigestPath = Join-Path $stagingRoot 'ProtocolManifest.sha256'
$manifestDigest = [System.IO.File]::ReadAllText($manifestDigestPath).Trim().ToLowerInvariant()
if ($manifestDigest -notmatch '^[0-9a-f]{64}$' -or $manifestDigest -ne (Get-LowerSHA256 $manifestPath)) {
    throw 'ProtocolManifest.sha256 与导出清单不一致。'
}

$dependency = Get-Content -LiteralPath (Join-Path $stagingRoot 'unity.dependencies.json') -Raw | ConvertFrom-Json
$protobufPackage = @($dependency.packages) | Where-Object { $_.id -eq 'Google.Protobuf' } | Select-Object -First 1
if ($null -eq $protobufPackage -or $protobufPackage.version -ne '3.36.0' -or
    $protobufPackage.requiredTarget -ne 'netstandard2.0' -or
    $protobufPackage.packageSHA256 -ne '45fbc1de83dd1915ecb7e90b3b3236d52806cedf2bd1a4f1f3647ddbee127440') {
    throw 'Unity protobuf 依赖锁与服务端事实源不一致。'
}

$manifest = Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json
$routes = @{}
foreach ($route in $manifest.routes) {
    if ($routes.ContainsKey($route.symbol)) {
        throw "协议清单存在重复路由符号：$($route.symbol)"
    }
    $routes[$route.symbol] = $route
}

foreach ($requiredRoute in @('SessionHandshake', 'SessionAuthenticate', 'SessionHeartbeat', 'GameEcho', 'GameRequestPush', 'GameNotificationPush')) {
    if (-not $routes.ContainsKey($requiredRoute)) {
        throw "协议清单缺少客户端必需路由：$requiredRoute"
    }
}

# 冻结事实常量绑定历史索引身份；输出改为 LF 后仍按原 CRLF 规范化字节计算，避免改变协议内容。
$bundleIndexDigest = [System.Convert]::ToHexString(
    [System.Security.Cryptography.SHA256]::HashData(
        $utf8.GetBytes((($bundleLines -join "`r`n") + "`r`n"))
    )
).ToLowerInvariant()
$factsLines = [System.Collections.Generic.List[string]]::new()
$factsLines.Add('// 此文件由 Tools/TGF/Sync-TGFUnityProtocol.ps1 生成，请勿手工修改。')
$factsLines.Add('// 唯一事实源：Server/TGFReference/protocol/ProtocolManifest.json。')
$factsLines.Add('namespace TGF.Game.Network.Contracts')
$factsLines.Add('{')
$factsLines.Add('    public static class TgfProtocolFacts')
$factsLines.Add('    {')
$factsLines.Add("        public const int SchemaVersion = $($manifest.schemaVersion);")
$factsLines.Add("        public const int ProtocolVersion = $($manifest.protocolVersion);")
$factsLines.Add("        public const int MinimumCompatibleProtocolVersion = $($manifest.minimumCompatibleProtocolVersion);")
$factsLines.Add("        public const string TgfVersion = `"$($manifest.tgfVersion)`";")
$factsLines.Add("        public const string ManifestSha256 = `"$manifestDigest`";")
$factsLines.Add("        public const string SchemaSha256 = `"$($manifest.schema.sourceSha256)`";")
$factsLines.Add("        public const string DescriptorSha256 = `"$($manifest.schema.descriptorSha256)`";")
$factsLines.Add("        public const string ProtocolBundleIndexSha256 = `"$bundleIndexDigest`";")
$factsLines.Add("        public const int HeartbeatIntervalMilliseconds = $($manifest.transport.heartbeatIntervalMs);")
$factsLines.Add("        public const int HeartbeatTimeoutMilliseconds = $($manifest.transport.heartbeatTimeoutMs);")
$factsLines.Add('    }')
$factsLines.Add('}')
$factsPath = Join-Path $stagingRoot 'TgfProtocolFacts.Generated.cs'
[System.IO.File]::WriteAllText($factsPath, (($factsLines -join "`n") + "`n"), $utf8)

$errorCodeLines = [System.Collections.Generic.List[string]]::new()
$errorCodeLines.Add('// 此文件由 Tools/TGF/Sync-TGFUnityProtocol.ps1 生成，请勿手工修改。')
$errorCodeLines.Add('// 唯一事实源：Server/TGFReference/protocol/ProtocolManifest.json。')
$errorCodeLines.Add('namespace TGF.Game.Network.Contracts')
$errorCodeLines.Add('{')
$errorCodeLines.Add('    public static class TgfProtocolErrorCodes')
$errorCodeLines.Add('    {')
$errorCodeNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
foreach ($errorCode in @($manifest.errorCodes) + @($manifest.frameworkErrorCodes)) {
    $identifier = Convert-ToGeneratedIdentifier $errorCode.name
    if (-not $errorCodeNames.Add($identifier)) {
        throw "协议清单错误码生成标识符重复：$identifier"
    }
    $errorCodeLines.Add("        public const int $identifier = $($errorCode.value);")
}
$errorCodeLines.Add('    }')
$errorCodeLines.Add('}')
$errorCodesPath = Join-Path $stagingRoot 'TgfProtocolErrorCodes.Generated.cs'
[System.IO.File]::WriteAllText($errorCodesPath, (($errorCodeLines -join "`n") + "`n"), $utf8)

$messageIdLines = [System.Collections.Generic.List[string]]::new()
$messageIdLines.Add('// 此文件由 Tools/TGF/Sync-TGFUnityProtocol.ps1 生成，请勿手工修改。')
$messageIdLines.Add('// 唯一事实源：Server/TGFReference/protocol/ProtocolManifest.json。')
$messageIdLines.Add('namespace TGF.Game.Network.Contracts')
$messageIdLines.Add('{')
$messageIdLines.Add('    public static class TgfProtocolMessageIds')
$messageIdLines.Add('    {')
foreach ($route in @($manifest.routes)) {
    if ($route.direction -eq 'request_response') {
        $messageIdLines.Add("        public const int $($route.symbol)Request = $($route.requestMessageId);")
        $messageIdLines.Add("        public const int $($route.symbol)Response = $($route.responseMessageId);")
    } elseif ($route.direction -eq 'push') {
        $messageIdLines.Add("        public const int $($route.symbol) = $($route.messageId);")
    } else {
        throw "协议清单包含不支持的路由方向：$($route.direction)"
    }
}
$messageIdLines.Add('    }')
$messageIdLines.Add('')
$messageIdLines.Add('    public static class TgfProtocolCatalog')
$messageIdLines.Add('    {')
foreach ($route in @($manifest.routes)) {
    $requiresAuthentication = if ($route.requiresAuthentication) { 'true' } else { 'false' }
    if ($route.direction -eq 'request_response') {
        $messageIdLines.Add("        public static readonly TgfRequestRoute $($route.symbol) = new TgfRequestRoute(`"$($route.route)`", TgfProtocolMessageIds.$($route.symbol)Request, TgfProtocolMessageIds.$($route.symbol)Response, $requiresAuthentication);")
    } else {
        $messageIdLines.Add("        public static readonly TgfPushRoute $($route.symbol) = new TgfPushRoute(`"$($route.route)`", TgfProtocolMessageIds.$($route.symbol), $requiresAuthentication);")
    }
}
$messageIdLines.Add('    }')
$messageIdLines.Add('}')
$messageIdsPath = Join-Path $stagingRoot 'TgfProtocolCatalog.Generated.cs'
[System.IO.File]::WriteAllText($messageIdsPath, (($messageIdLines -join "`n") + "`n"), $utf8)

$targetFiles = [ordered]@{
    'Contracts\FrameworkProtocol.cs' = Join-Path $stagingRoot 'FrameworkProtocol.cs'
    'Contracts\framework_protocol.proto' = Join-Path $stagingRoot 'framework_protocol.proto'
    'Contracts\framework_protocol.pb' = Join-Path $stagingRoot 'framework_protocol.pb'
    'MessageIds\TgfProtocolCatalog.Generated.cs' = $messageIdsPath
    'ErrorCodes\TgfProtocolErrorCodes.Generated.cs' = $errorCodesPath
    'Codec\TgfProtocolFacts.Generated.cs' = $factsPath
    'Codec\ProtocolManifest.sha256' = $manifestDigestPath
    'Codec\ProtocolBundle.sha256' = $bundleIndex
    'Codec\unity.dependencies.json' = Join-Path $stagingRoot 'unity.dependencies.json'
    'ProtocolManifest.json' = $manifestPath
}

foreach ($entry in $targetFiles.GetEnumerator()) {
    Sync-File -Source $entry.Value -Destination (Join-Path $generatedRoot $entry.Key) -Label $entry.Key
}

$asmrefPath = Join-Path $generatedRoot 'TGF.Game.Network.Contracts.AOT.asmref'
if (-not (Test-Path -LiteralPath $asmrefPath -PathType Leaf)) {
    throw "网络生成目录缺少程序集引用：$asmrefPath"
}
$asmref = Get-Content -LiteralPath $asmrefPath -Raw | ConvertFrom-Json
if ($asmref.reference -ne "GUID:$contractsAssemblyGuid") {
    throw '网络生成目录必须通过 asmref 归属 TGF.Game.Network.Contracts.AOT，禁止泄漏到 Assembly-CSharp。'
}

$requiredDirectories = @($contractsRoot, $messageIdsRoot, $errorCodesRoot, $codecRoot)
foreach ($directory in $requiredDirectories) {
    if (-not (Test-Path -LiteralPath $directory -PathType Container)) {
        throw "网络生成目录缺少指南规定的职责目录：$directory"
    }
}

$allowedRelativeFiles = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
[void]$allowedRelativeFiles.Add('TGF.Game.Network.Contracts.AOT.asmref')
foreach ($relativePath in $targetFiles.Keys) {
    [void]$allowedRelativeFiles.Add($relativePath)
}

$unexpectedFiles = @(
    Get-ChildItem -LiteralPath $generatedRoot -Recurse -File |
        Where-Object { $_.Extension -ne '.meta' } |
        ForEach-Object { [System.IO.Path]::GetRelativePath($generatedRoot, $_.FullName) } |
        Where-Object { -not $allowedRelativeFiles.Contains($_) }
)
if ($unexpectedFiles.Count -gt 0) {
    throw "网络生成目录包含未声明文件：$($unexpectedFiles -join ', ')"
}

if ($Check) {
    $legacyRoots = @(
        (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\Generated'),
        (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\ProtocolSource')
    )
    $remainingLegacyRoots = @($legacyRoots | Where-Object { Test-Path -LiteralPath $_ })
    if ($remainingLegacyRoots.Count -gt 0) {
        throw "旧网络生成目录仍然存在：$($remainingLegacyRoots -join ', ')"
    }

    foreach ($assetPath in @($asmrefPath) + @($targetFiles.Keys | ForEach-Object { Join-Path $generatedRoot $_ })) {
        if (-not (Test-Path -LiteralPath ($assetPath + '.meta') -PathType Leaf)) {
            throw "网络生成资产缺少 Unity 元数据：$assetPath.meta"
        }
    }

    Write-Output '[TGF_UNITY_PROTOCOL_SYNC_VERIFIED]'
} else {
    Remove-LegacyGeneratedRoot (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\Generated')
    Remove-LegacyGeneratedRoot (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\ProtocolSource')
    Write-Output '[TGF_UNITY_PROTOCOL_SYNCED]'
}

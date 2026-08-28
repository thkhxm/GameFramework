[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))

function Assert-Utf8NoBomLf([string]$Path) {
    $bytes = [System.IO.File]::ReadAllBytes($Path)
    if ($bytes.Length -ge 3 -and
        $bytes[0] -eq 0xEF -and
        $bytes[1] -eq 0xBB -and
        $bytes[2] -eq 0xBF) {
        throw "Unity 协议冻结文件包含 UTF-8 BOM：$Path"
    }

    try {
        [void][System.Text.UTF8Encoding]::new($false, $true).GetString($bytes)
    } catch [System.Text.DecoderFallbackException] {
        throw "Unity 协议冻结文件不是合法 UTF-8：$Path"
    }

    if ([System.Array]::IndexOf($bytes, [byte]0x0D) -ge 0) {
        throw "Unity 协议冻结文件包含 CR 字节，必须仅使用 LF：$Path"
    }
    if ($bytes.Length -eq 0 -or $bytes[$bytes.Length - 1] -ne 0x0A) {
        throw "Unity 协议冻结文件必须以 LF 结尾：$Path"
    }
}

& (Join-Path $PSScriptRoot 'Sync-TGFUnityProtocol.ps1') -Check | Out-Host

$packages = [xml](Get-Content -LiteralPath (Join-Path $repositoryRoot 'Assets\packages.config') -Raw)
$protobuf = @($packages.packages.package) | Where-Object { $_.id -eq 'Google.Protobuf' } | Select-Object -First 1
if ($null -eq $protobuf -or $protobuf.version -ne '3.36.0') {
    throw 'Assets/packages.config 未锁定 Google.Protobuf 3.36.0。'
}

$protobufDll = Join-Path $repositoryRoot 'Assets\Packages\Google.Protobuf.3.36.0\lib\netstandard2.0\Google.Protobuf.dll'
if (-not (Test-Path -LiteralPath $protobufDll -PathType Leaf)) {
    throw "NuGet 还原缺少 Google.Protobuf 3.36.0 netstandard2.0 运行库：$protobufDll"
}

$generatedRoot = Join-Path $repositoryRoot 'Assets\Game\Generated\Network'
$requiredGeneratedFiles = @(
    'Contracts\FrameworkProtocol.cs',
    'Contracts\framework_protocol.proto',
    'Contracts\framework_protocol.pb',
    'MessageIds\TgfProtocolCatalog.Generated.cs',
    'ErrorCodes\TgfProtocolErrorCodes.Generated.cs',
    'Codec\TgfProtocolFacts.Generated.cs',
    'Codec\ProtocolManifest.sha256',
    'Codec\ProtocolBundle.sha256',
    'Codec\unity.dependencies.json',
    'ProtocolManifest.json'
)
foreach ($relativePath in $requiredGeneratedFiles) {
    $assetPath = Join-Path $generatedRoot $relativePath
    if (-not (Test-Path -LiteralPath $assetPath -PathType Leaf) -or
        -not (Test-Path -LiteralPath ($assetPath + '.meta') -PathType Leaf)) {
        throw "指南规定的网络生成资产或 Unity 元数据缺失：$relativePath"
    }
}

$requiredLfGeneratedFiles = @(
    'Contracts\FrameworkProtocol.cs',
    'Contracts\framework_protocol.proto',
    'MessageIds\TgfProtocolCatalog.Generated.cs',
    'ErrorCodes\TgfProtocolErrorCodes.Generated.cs',
    'Codec\TgfProtocolFacts.Generated.cs',
    'Codec\ProtocolManifest.sha256',
    'Codec\ProtocolBundle.sha256',
    'Codec\unity.dependencies.json',
    'ProtocolManifest.json'
)
foreach ($relativePath in $requiredLfGeneratedFiles) {
    Assert-Utf8NoBomLf -Path (Join-Path $generatedRoot $relativePath)
}

$asmrefPath = Join-Path $generatedRoot 'TGF.Game.Network.Contracts.AOT.asmref'
$asmref = Get-Content -LiteralPath $asmrefPath -Raw | ConvertFrom-Json
if ($asmref.reference -ne 'GUID:23032a5140336cf4ca29de4a37a452e1') {
    throw '网络生成目录没有通过 asmref 归属 TGF.Game.Network.Contracts.AOT。'
}

$legacyGeneratedRoots = @(
    (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\Generated'),
    (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts\ProtocolSource')
)
$remainingLegacyRoots = @($legacyGeneratedRoots | Where-Object { Test-Path -LiteralPath $_ })
if ($remainingLegacyRoots.Count -gt 0) {
    throw "旧网络生成目录不得与指南规定目录并存：$($remainingLegacyRoots -join ', ')"
}

$generatedCSharpFiles = Get-ChildItem -LiteralPath $generatedRoot -Recurse -File -Filter *.cs
$allowedGeneratedHeaders = @(
    '// 此文件由 Tools/TGF/Sync-TGFUnityProtocol.ps1 生成，请勿手工修改。',
    '// 此文件由 protobuf 编译器生成，请勿手工修改。'
)
foreach ($generatedFile in $generatedCSharpFiles) {
    $firstLine = [System.IO.File]::ReadLines($generatedFile.FullName) | Select-Object -First 1
    if ($firstLine -notin $allowedGeneratedHeaders) {
        throw "网络 C# 生成物缺少不可手改声明：$($generatedFile.FullName)"
    }
}

$protobufAsmdefs = @(
    'Assets\Game\AOT\Infrastructure\Network\Contracts\TGF.Game.Network.Contracts.AOT.asmdef',
    'Assets\Game\AOT\Infrastructure\Network\Transport\TGF.Game.Network.Transport.AOT.asmdef',
    'Assets\Game\HotUpdate\NetworkHandlers\TGF.Game.HotUpdate.NetworkHandlers.asmdef',
    'Assets\Game\Tests\EditMode\Stage6\TGF.Game.Tests.EditMode.Stage6.asmdef',
    'Assets\Game\Tests\PlayMode\Stage6\TGF.Game.Tests.PlayMode.Stage6.asmdef'
)
foreach ($relativePath in $protobufAsmdefs) {
    $asmdef = Get-Content -LiteralPath (Join-Path $repositoryRoot $relativePath) -Raw | ConvertFrom-Json
    if (-not $asmdef.overrideReferences -or 'Google.Protobuf.dll' -notin @($asmdef.precompiledReferences)) {
        throw "程序集未显式锁定 Google.Protobuf.dll：$relativePath"
    }
}

$ownedRoots = @(
    (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Contracts'),
    (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network\Transport'),
    $generatedRoot,
    (Join-Path $repositoryRoot 'Assets\Game\HotUpdate\NetworkHandlers'),
    (Join-Path $repositoryRoot 'Assets\Game\Tests\EditMode\Stage6'),
    (Join-Path $repositoryRoot 'Assets\Game\Tests\PlayMode\Stage6'),
    (Join-Path $repositoryRoot 'Assets\Plugins\WebGL')
)

$violations = foreach ($root in $ownedRoots) {
    if (-not (Test-Path -LiteralPath $root)) {
        continue
    }
    Get-ChildItem -LiteralPath $root -Recurse -File -Include *.cs,*.jslib,*.md |
        Select-String -Pattern 'TODO|FIXME|fake success|Bearer\s+[A-Za-z0-9._-]+|login_token\s*[:=]\s*[^*\s]' -CaseSensitive
}
if ($violations) {
    throw "阶段六客户端静态检查发现占位或敏感内容：$($violations.Path -join ', ')"
}

$hotUpdateViolations = Get-ChildItem -LiteralPath (Join-Path $repositoryRoot 'Assets\Game\HotUpdate\NetworkHandlers') -Recurse -File -Filter *.cs |
    Select-String -Pattern 'UnityEngine|Unity\.Jobs|Unity\.Entities|Unity\.Collections|Unity\.Burst|System\.Runtime\.InteropServices'
if ($hotUpdateViolations) {
    throw "HotUpdate 网络处理器引用了禁止依赖：$($hotUpdateViolations.Path -join ', ')"
}

$hardCodedProtocolErrors = Get-ChildItem -LiteralPath (Join-Path $repositoryRoot 'Assets\Game\AOT\Infrastructure\Network') -Recurse -File -Filter *.cs |
    Where-Object { $_.FullName -notlike "$generatedRoot*" } |
    Select-String -Pattern 'case\s+(?:-429|1001|1002|1003|1101|1102|1404|1500)\s*:'
if ($hardCodedProtocolErrors) {
    throw "网络运行时代码硬编码了服务端错误码：$($hardCodedProtocolErrors.Path -join ', ')"
}

$compileLogRoot = Join-Path $repositoryRoot 'Logs\CI\TGF\static-compile'
New-Item -ItemType Directory -Path $compileLogRoot -Force | Out-Null
$targetsPath = Join-Path $PSScriptRoot 'Stage6StaticCompile.targets'

$requiredProjects = @(
    'TGF.Game.Network.Contracts.AOT.csproj',
    'TGF.Game.Network.Transport.AOT.csproj',
    'TGF.Game.HotUpdate.NetworkHandlers.csproj',
    'TGF.Game.Tests.EditMode.Stage5.csproj'
)
$missingProjects = @($requiredProjects | Where-Object {
    -not (Test-Path -LiteralPath (Join-Path $repositoryRoot $_) -PathType Leaf)
})
if ($missingProjects.Count -gt 0) {
    throw "Unity 生成的项目文件缺失，阶段六静态编译不得跳过：$($missingProjects -join ', ')。请先用当前项目锁定的 Unity Editor 完成一次项目导入并重新生成工程文件。"
}

$webGlProject = Join-Path $repositoryRoot 'TGF.Game.Network.Transport.AOT.csproj'
$webGlCompileLog = Join-Path $compileLogRoot 'TGF.Game.Network.Transport.AOT.WebGL.csproj.log'
& dotnet build $webGlProject `
    --no-restore `
    -v:minimal `
    '-p:DefineConstants=UNITY_WEBGL%3BUNITY_INCLUDE_TESTS' `
    "-p:CustomBeforeMicrosoftCommonTargets=$targetsPath" `
    2>&1 | Out-File -LiteralPath $webGlCompileLog -Encoding utf8
if ($LASTEXITCODE -ne 0) {
    throw "阶段六 WebGL 条件编译失败。日志位于 $compileLogRoot。"
}

$runtimeProjects = @(
    'TGF.Game.Network.Contracts.AOT.csproj',
    'TGF.Game.Network.Transport.AOT.csproj',
    'TGF.Game.HotUpdate.NetworkHandlers.csproj'
)
foreach ($projectName in $runtimeProjects) {
    $projectPath = Join-Path $repositoryRoot $projectName
    $logPath = Join-Path $compileLogRoot ($projectName + '.log')
    & dotnet build $projectPath `
        --no-restore `
        -v:minimal `
        "-p:CustomBeforeMicrosoftCommonTargets=$targetsPath" `
        2>&1 | Out-File -LiteralPath $logPath -Encoding utf8
    if ($LASTEXITCODE -ne 0) {
        throw "阶段六运行时程序集静态编译失败：$projectName。日志位于 $compileLogRoot。"
    }
}

$testHostProject = Join-Path $repositoryRoot 'TGF.Game.Tests.EditMode.Stage5.csproj'
$testCompileLog = Join-Path $compileLogRoot 'Stage6Tests.log'
& dotnet build $testHostProject `
    --no-restore `
    -v:minimal `
    "-p:CustomBeforeMicrosoftCommonTargets=$targetsPath" `
    2>&1 | Out-File -LiteralPath $testCompileLog -Encoding utf8
if ($LASTEXITCODE -ne 0) {
    throw "阶段六测试源静态编译失败。日志位于 $compileLogRoot。"
}

Write-Output '[TGF_UNITY_CLIENT_STATIC_READY]'

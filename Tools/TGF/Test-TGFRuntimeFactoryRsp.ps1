[CmdletBinding()]
param(
    [string]$UnityEditorPath = ''
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$beeArtifactsRoot = Join-Path $repositoryRoot 'Library\Bee\artifacts'
$cacheRoot = Join-Path $PSScriptRoot '.cache\static-compile\runtime-factory-rsp'

function Get-CurrentResponseFileSet {
    if (-not (Test-Path -LiteralPath $beeArtifactsRoot -PathType Container)) {
        throw '缺少 Unity Bee 编译工件；请先让 Unity 完成一次工程导入，再执行响应文件静态编译。'
    }

    $requiredGeneratedSources = @(
        'Assets/Game/Generated/Network/Contracts/FrameworkProtocol.cs',
        'Assets/Game/Generated/Network/MessageIds/TgfProtocolCatalog.Generated.cs',
        'Assets/Game/Generated/Network/ErrorCodes/TgfProtocolErrorCodes.Generated.cs',
        'Assets/Game/Generated/Network/Codec/TgfProtocolFacts.Generated.cs'
    )
    $candidates = @()
    foreach ($contractsRsp in Get-ChildItem -LiteralPath $beeArtifactsRoot -Recurse -File -Filter 'TGF.Game.Network.Contracts.AOT.rsp') {
        $directory = $contractsRsp.DirectoryName
        $transportRsp = Join-Path $directory 'TGF.Game.Network.Transport.AOT.rsp'
        $editModeRsp = Join-Path $directory 'TGF.Game.Tests.EditMode.Stage6.rsp'
        $contractsReference = Join-Path $directory 'TGF.Game.Network.Contracts.AOT.ref.dll'
        if (-not (Test-Path -LiteralPath $transportRsp -PathType Leaf) -or
            -not (Test-Path -LiteralPath $editModeRsp -PathType Leaf) -or
            -not (Test-Path -LiteralPath $contractsReference -PathType Leaf)) {
            continue
        }

        $contractsText = (Get-Content -LiteralPath $contractsRsp.FullName -Raw) -replace '\\', '/'
        $containsCurrentLayout = $true
        foreach ($source in $requiredGeneratedSources) {
            if (-not $contractsText.Contains($source, [StringComparison]::Ordinal)) {
                $containsCurrentLayout = $false
                break
            }
        }
        if (-not $containsCurrentLayout) {
            continue
        }

        $transportText = (Get-Content -LiteralPath $transportRsp -Raw) -replace '\\', '/'
        if (-not $transportText.Contains(
                'Assets/Game/AOT/Infrastructure/Network/Transport/TgfRuntimeNetworkFactory.cs',
                [StringComparison]::Ordinal)) {
            continue
        }

        $candidates += [pscustomobject]@{
            Transport = $transportRsp
            EditMode = $editModeRsp
            ContractsReference = $contractsReference
            Freshness = (Get-Item -LiteralPath $contractsReference).LastWriteTimeUtc
        }
    }

    $selected = $candidates | Sort-Object Freshness -Descending | Select-Object -First 1
    if ($null -eq $selected) {
        throw '缺少包含当前 Assets/Game/Generated/Network 布局的完整 Bee 响应文件集；请先让 Unity 完成一次工程导入。'
    }

    return $selected
}

function Resolve-UnityEditorPath {
    param(
        [string]$ExplicitPath,
        [string[]]$ResponseLines
    )

    if (-not [string]::IsNullOrWhiteSpace($ExplicitPath)) {
        return [System.IO.Path]::GetFullPath($ExplicitPath)
    }

    foreach ($line in $ResponseLines) {
        if ($line -notmatch '^[/-]r:"(?<path>.+?[\\/]Editor[\\/]Data[\\/].+?)"$') {
            continue
        }

        $referencePath = $Matches.path -replace '/', '\'
        $dataMarker = '\Data\'
        $dataIndex = $referencePath.IndexOf($dataMarker, [StringComparison]::OrdinalIgnoreCase)
        if ($dataIndex -gt 0) {
            return $referencePath.Substring(0, $dataIndex)
        }
    }

    throw '无法从 Unity Bee 响应文件确定 Editor 路径；请显式传入 -UnityEditorPath。'
}

function Get-CSharpCompiler {
    param([Parameter(Mandatory = $true)][string]$EditorPath)

    $dotnetHost = Join-Path $EditorPath 'Data\DotNetSdk\dotnet.exe'
    $sdkRoot = Join-Path $EditorPath 'Data\DotNetSdk\sdk'
    if (-not (Test-Path -LiteralPath $dotnetHost -PathType Leaf) -or
        -not (Test-Path -LiteralPath $sdkRoot -PathType Container)) {
        throw 'Unity Editor 缺少内置 .NET SDK，无法执行 Roslyn 响应文件编译。'
    }

    $sdk = Get-ChildItem -LiteralPath $sdkRoot -Directory |
        Sort-Object { [version]$_.Name } -Descending |
        Select-Object -First 1
    if ($null -eq $sdk) {
        throw 'Unity Editor 内置 .NET SDK 目录为空。'
    }

    $compiler = Join-Path $sdk.FullName 'Roslyn\bincore\csc.dll'
    if (-not (Test-Path -LiteralPath $compiler -PathType Leaf)) {
        throw "Unity Editor 内置 Roslyn 编译器不存在：$compiler"
    }

    return [pscustomobject]@{
        DotnetHost = $dotnetHost
        Compiler = $compiler
    }
}

function Convert-ToResponsePath {
    param([Parameter(Mandatory = $true)][string]$Path)

    return ([System.IO.Path]::GetFullPath($Path) -replace '\\', '/')
}

function Add-ResponseEntryIfMissing {
    param(
        [Parameter(Mandatory = $true)][System.Collections.Generic.List[string]]$Lines,
        [Parameter(Mandatory = $true)][string]$Entry
    )

    if (-not $Lines.Contains($Entry)) {
        $Lines.Add($Entry)
    }
}

function New-DerivedResponseFile {
    param(
        [Parameter(Mandatory = $true)][string]$SourcePath,
        [Parameter(Mandatory = $true)][string]$DestinationPath,
        [Parameter(Mandatory = $true)][string]$OutputAssembly,
        [Parameter(Mandatory = $true)][string]$ReferenceAssembly,
        [string[]]$AdditionalReferences = @(),
        [string[]]$AdditionalSources = @(),
        [string]$TransportReferenceReplacement = ''
    )

    $lines = [System.Collections.Generic.List[string]]::new()
    foreach ($line in Get-Content -LiteralPath $SourcePath) {
        if ($line -match '^[/-]out:') {
            $lines.Add('-out:"' + (Convert-ToResponsePath $OutputAssembly) + '"')
            continue
        }
        if ($line -match '^[/-]refout:') {
            $lines.Add('-refout:"' + (Convert-ToResponsePath $ReferenceAssembly) + '"')
            continue
        }
        if ($line -match '^[/-]analyzer:' -or $line -match '^[/-]additionalfile:') {
            continue
        }
        if (-not [string]::IsNullOrWhiteSpace($TransportReferenceReplacement) -and
            $line -match '^[/-]r:".+[\\/]TGF\.Game\.Network\.Transport\.AOT\.ref\.dll"$') {
            $lines.Add('-r:"' + (Convert-ToResponsePath $TransportReferenceReplacement) + '"')
            continue
        }
        $lines.Add($line)
    }

    foreach ($reference in $AdditionalReferences) {
        if (-not (Test-Path -LiteralPath $reference -PathType Leaf)) {
            throw "响应文件引用不存在：$reference"
        }
        Add-ResponseEntryIfMissing $lines ('-r:"' + (Convert-ToResponsePath $reference) + '"')
    }
    foreach ($source in $AdditionalSources) {
        if (-not (Test-Path -LiteralPath $source -PathType Leaf)) {
            throw "响应文件源文件不存在：$source"
        }
        Add-ResponseEntryIfMissing $lines ('"' + (Convert-ToResponsePath $source) + '"')
    }

    Set-Content -LiteralPath $DestinationPath -Value $lines -Encoding utf8
}

function Invoke-ResponseCompile {
    param(
        [Parameter(Mandatory = $true)]$Compiler,
        [Parameter(Mandatory = $true)][string]$ResponsePath,
        [Parameter(Mandatory = $true)][string]$LogPath,
        [Parameter(Mandatory = $true)][string]$FailureMessage
    )

    $responseArgument = '@"' + $ResponsePath + '"'
    Push-Location $repositoryRoot
    try {
        & $Compiler.DotnetHost $Compiler.Compiler $responseArgument 2>&1 |
            Out-File -LiteralPath $LogPath -Encoding utf8
        if ($LASTEXITCODE -ne 0) {
            throw "$FailureMessage 日志位于 $LogPath"
        }
    }
    finally {
        Pop-Location
    }
}

$responseFileSet = Get-CurrentResponseFileSet
$transportSourceRsp = $responseFileSet.Transport
$editModeSourceRsp = $responseFileSet.EditMode
$transportRspLines = @(Get-Content -LiteralPath $transportSourceRsp)
$resolvedEditorPath = Resolve-UnityEditorPath $UnityEditorPath $transportRspLines
$compiler = Get-CSharpCompiler $resolvedEditorPath

New-Item -ItemType Directory -Path $cacheRoot -Force | Out-Null

$contractsReference = Join-Path (Split-Path $transportSourceRsp -Parent) 'TGF.Game.Contracts.AOT.ref.dll'
$foundationReference = Join-Path (Split-Path $transportSourceRsp -Parent) 'TGF.Game.Foundation.AOT.ref.dll'
$transportOutput = Join-Path $cacheRoot 'TGF.Game.Network.Transport.AOT.RuntimeFactory.dll'
$transportRefOutput = Join-Path $cacheRoot 'TGF.Game.Network.Transport.AOT.RuntimeFactory.ref.dll'
$transportRsp = Join-Path $cacheRoot 'TGF.Game.Network.Transport.AOT.RuntimeFactory.rsp'
$transportLog = Join-Path $cacheRoot 'TGF.Game.Network.Transport.AOT.RuntimeFactory.log'

New-DerivedResponseFile `
    -SourcePath $transportSourceRsp `
    -DestinationPath $transportRsp `
    -OutputAssembly $transportOutput `
    -ReferenceAssembly $transportRefOutput `
    -AdditionalReferences @($contractsReference, $foundationReference)
Invoke-ResponseCompile `
    -Compiler $compiler `
    -ResponsePath $transportRsp `
    -LogPath $transportLog `
    -FailureMessage 'TGF 运行时工厂程序集响应文件编译失败。'

if (-not (Test-Path -LiteralPath $transportOutput -PathType Leaf) -or
    -not (Test-Path -LiteralPath $transportRefOutput -PathType Leaf)) {
    throw 'TGF 运行时工厂响应文件编译未生成程序集或引用程序集。'
}

$editModeOutput = Join-Path $cacheRoot 'TGF.Game.Tests.EditMode.Stage6.RuntimeFactory.dll'
$editModeRefOutput = Join-Path $cacheRoot 'TGF.Game.Tests.EditMode.Stage6.RuntimeFactory.ref.dll'
$editModeRsp = Join-Path $cacheRoot 'TGF.Game.Tests.EditMode.Stage6.RuntimeFactory.rsp'
$editModeLog = Join-Path $cacheRoot 'TGF.Game.Tests.EditMode.Stage6.RuntimeFactory.log'

New-DerivedResponseFile `
    -SourcePath $editModeSourceRsp `
    -DestinationPath $editModeRsp `
    -OutputAssembly $editModeOutput `
    -ReferenceAssembly $editModeRefOutput `
    -AdditionalReferences @($contractsReference, $foundationReference) `
    -TransportReferenceReplacement $transportRefOutput
Invoke-ResponseCompile `
    -Compiler $compiler `
    -ResponsePath $editModeRsp `
    -LogPath $editModeLog `
    -FailureMessage '阶段六 EditMode 测试响应文件编译失败。'

if (-not (Test-Path -LiteralPath $editModeOutput -PathType Leaf)) {
    throw '阶段六 EditMode 测试响应文件编译未生成程序集。'
}

Write-Output '[TGF_RUNTIME_FACTORY_RSP_READY]'

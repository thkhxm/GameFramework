[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-ContentRecords {
    param(
        [Parameter(Mandatory)][string]$Root,
        [string[]]$Extensions = @()
    )

    $rootPath = [System.IO.Path]::GetFullPath($Root).TrimEnd([System.IO.Path]::DirectorySeparatorChar)
    if (-not (Test-Path -LiteralPath $rootPath -PathType Container)) {
        throw "正式生成目录不存在：$rootPath"
    }

    $records = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath $rootPath -File -Recurse | Sort-Object FullName) {
        if ($file.Extension -eq '.meta') {
            continue
        }
        if ($Extensions.Count -gt 0 -and $file.Extension -notin $Extensions) {
            throw "正式生成目录包含未声明文件类型：$($file.FullName)"
        }

        $relative = $file.FullName.Substring($rootPath.Length).TrimStart(
            [System.IO.Path]::DirectorySeparatorChar).Replace('\', '/')
        # 资源 ID 由 Stage3ResourceIdGenerator 单独生成并校验，不属于 Luban 输出。
        if ($relative -ceq 'Resources/GameResourceIds.Generated.cs') {
            continue
        }
        $records[$relative] = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    }
    return $records
}

function Assert-RecordsEqual {
    param(
        [Parameter(Mandatory)][System.Collections.IDictionary]$Expected,
        [Parameter(Mandatory)][System.Collections.IDictionary]$Actual,
        [Parameter(Mandatory)][string]$Label
    )

    $paths = @($Expected.Keys + $Actual.Keys | Sort-Object -Unique)
    $differences = foreach ($path in $paths) {
        if (-not $Expected.Contains($path) `
            -or -not $Actual.Contains($path) `
            -or $Expected[$path] -cne $Actual[$path]) {
            $path
        }
    }
    $differenceArray = @($differences)
    if ($differenceArray.Count -gt 0) {
        throw "$Label 与 Luban 4.11.0 现场生成结果不一致：$($differenceArray -join ', ')"
    }
}

$projectRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..\..'))
$verificationRoot = Join-Path $projectRoot 'Tools\Luban\.verification\formal-output-check'
$generatedCode = Join-Path $verificationRoot 'Code'
$generatedData = Join-Path $verificationRoot 'Data'
$generatedManifest = Join-Path $verificationRoot 'ConfigPackageManifest.json'

& (Join-Path $PSScriptRoot 'Invoke-Luban.ps1') `
    -OutputCodeDirectory $generatedCode `
    -OutputDataDirectory $generatedData `
    -ManifestPath $generatedManifest

$formalCode = Join-Path $projectRoot 'Assets\Game\HotUpdate\ConfigGenerated\Generated'
$formalData = Join-Path $projectRoot 'Assets\Game\Content\ConfigPackage\Data'
$formalManifest = Join-Path $projectRoot 'Assets\Game\Content\ConfigPackage\ConfigPackageManifest.json'

Assert-RecordsEqual `
    -Expected (Get-ContentRecords -Root $generatedCode -Extensions @('.cs')) `
    -Actual (Get-ContentRecords -Root $formalCode -Extensions @('.cs')) `
    -Label '正式 C# 生成物'
Assert-RecordsEqual `
    -Expected (Get-ContentRecords -Root $generatedData -Extensions @('.bytes')) `
    -Actual (Get-ContentRecords -Root $formalData -Extensions @('.bytes')) `
    -Label '正式二进制生成物'

$generatedManifestHash = (Get-FileHash -LiteralPath $generatedManifest -Algorithm SHA256).Hash
$formalManifestHash = (Get-FileHash -LiteralPath $formalManifest -Algorithm SHA256).Hash
if ($generatedManifestHash -cne $formalManifestHash) {
    throw '正式 ConfigPackageManifest.json 与 Luban 现场生成结果不一致。'
}

Write-Output '[FRAMEWORK_LUBAN_FORMAL_OUTPUTS_READY] 正式代码、数据与清单逐文件一致。'

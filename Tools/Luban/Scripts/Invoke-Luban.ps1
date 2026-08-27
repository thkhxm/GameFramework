[CmdletBinding()]
param(
    [string]$OutputCodeDirectory,
    [string]$OutputDataDirectory,
    [string]$ManifestPath,
    [switch]$ForceBootstrap
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-TreeFingerprint {
    param([Parameter(Mandatory)][string]$Root)

    $rootPath = [System.IO.Path]::GetFullPath($Root).TrimEnd([System.IO.Path]::DirectorySeparatorChar)
    $records = [System.Collections.Generic.List[object]]::new()
    $fingerprintText = [System.Text.StringBuilder]::new()
    foreach ($file in Get-ChildItem -LiteralPath $rootPath -File -Recurse | Sort-Object FullName) {
        $relativePath = $file.FullName.Substring($rootPath.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar).Replace('\', '/')
        $sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        $records.Add([ordered]@{
            path = $relativePath
            size = $file.Length
            sha256 = $sha256
        })
        [void]$fingerprintText.Append($relativePath).Append([char]0).Append($file.Length).Append([char]0).Append($sha256).Append("`n")
    }

    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($fingerprintText.ToString())
        $fingerprint = ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }

    return [pscustomobject]@{
        Fingerprint = $fingerprint
        Records = $records
    }
}

function Reset-SafeOutputDirectory {
    param(
        [Parameter(Mandatory)][string]$WorkspaceRoot,
        [Parameter(Mandatory)][string]$LubanRoot,
        [Parameter(Mandatory)][string]$Path
    )

    $comparison = if ($env:OS -eq 'Windows_NT') {
        [System.StringComparison]::OrdinalIgnoreCase
    }
    else {
        [System.StringComparison]::Ordinal
    }
    $separator = [System.IO.Path]::DirectorySeparatorChar
    $workspacePath = [System.IO.Path]::GetFullPath($WorkspaceRoot).TrimEnd($separator)
    $outputPath = [System.IO.Path]::GetFullPath($Path).TrimEnd($separator)
    if (-not $outputPath.StartsWith($workspacePath + $separator, $comparison)) {
        throw "输出目录必须位于当前项目内：$outputPath"
    }

    $protectedPaths = @(
        $workspacePath,
        [System.IO.Path]::GetFullPath((Join-Path $workspacePath 'Assets')).TrimEnd($separator),
        [System.IO.Path]::GetFullPath((Join-Path $workspacePath 'Packages')).TrimEnd($separator),
        [System.IO.Path]::GetFullPath((Join-Path $workspacePath 'ProjectSettings')).TrimEnd($separator),
        [System.IO.Path]::GetFullPath($LubanRoot).TrimEnd($separator),
        [System.IO.Path]::GetFullPath((Join-Path $LubanRoot 'Config')).TrimEnd($separator),
        [System.IO.Path]::GetFullPath((Join-Path $LubanRoot 'Data')).TrimEnd($separator),
        [System.IO.Path]::GetFullPath((Join-Path $LubanRoot 'Schema')).TrimEnd($separator),
        [System.IO.Path]::GetFullPath((Join-Path $LubanRoot 'Scripts')).TrimEnd($separator)
    )
    foreach ($protectedPath in $protectedPaths) {
        if ($outputPath.Equals($protectedPath, $comparison) -or $protectedPath.StartsWith($outputPath + $separator, $comparison)) {
            throw "拒绝把受保护目录作为生成输出：$outputPath"
        }
    }

    if (Test-Path -LiteralPath $outputPath) {
        Remove-Item -LiteralPath $outputPath -Recurse -Force
    }
    New-Item -ItemType Directory -Path $outputPath | Out-Null
}

$lubanRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if ([string]::IsNullOrWhiteSpace($OutputCodeDirectory)) {
    $OutputCodeDirectory = Join-Path $lubanRoot 'Output/Code'
}
if ([string]::IsNullOrWhiteSpace($OutputDataDirectory)) {
    $OutputDataDirectory = Join-Path $lubanRoot 'Output/Data'
}
if ([string]::IsNullOrWhiteSpace($ManifestPath)) {
    $ManifestPath = Join-Path $lubanRoot 'Output/ConfigPackageManifest.json'
}

$OutputCodeDirectory = [System.IO.Path]::GetFullPath($OutputCodeDirectory)
$OutputDataDirectory = [System.IO.Path]::GetFullPath($OutputDataDirectory)
$ManifestPath = [System.IO.Path]::GetFullPath($ManifestPath)
$workspaceRoot = [System.IO.Path]::GetFullPath((Join-Path $lubanRoot '../..'))

$pathComparison = if ($env:OS -eq 'Windows_NT') {
    [System.StringComparison]::OrdinalIgnoreCase
}
else {
    [System.StringComparison]::Ordinal
}
$separator = [System.IO.Path]::DirectorySeparatorChar
if ($OutputCodeDirectory.Equals($OutputDataDirectory, $pathComparison) `
    -or $OutputCodeDirectory.StartsWith($OutputDataDirectory.TrimEnd($separator) + $separator, $pathComparison) `
    -or $OutputDataDirectory.StartsWith($OutputCodeDirectory.TrimEnd($separator) + $separator, $pathComparison)) {
    throw '代码输出目录与数据输出目录不得相同或互相包含。'
}

& (Join-Path $PSScriptRoot 'Get-Luban.ps1') -Force:$ForceBootstrap

$toolchain = @{}
foreach ($line in Get-Content -LiteralPath (Join-Path $lubanRoot 'Config/toolchain.env')) {
    $trimmed = $line.Trim()
    if ($trimmed.Length -eq 0 -or $trimmed.StartsWith('#')) {
        continue
    }
    $parts = $trimmed.Split(@('='), 2)
    $toolchain[$parts[0]] = $parts[1]
}

$package = Get-Content -LiteralPath (Join-Path $lubanRoot 'Config/package.json') -Raw | ConvertFrom-Json
$sourceMetadata = Get-Content -LiteralPath (Join-Path $lubanRoot 'Data/package_metadata.json') -Raw | ConvertFrom-Json
foreach ($property in @('schemaVersion', 'dataVersion', 'minimumClientVersion')) {
    if ($package.$property -ne $sourceMetadata.$property) {
        throw "Config/package.json 与 Data/package_metadata.json 的 $property 不一致。"
    }
}

Reset-SafeOutputDirectory -WorkspaceRoot $workspaceRoot -LubanRoot $lubanRoot -Path $OutputCodeDirectory
Reset-SafeOutputDirectory -WorkspaceRoot $workspaceRoot -LubanRoot $lubanRoot -Path $OutputDataDirectory
New-Item -ItemType Directory -Path ([System.IO.Path]::GetDirectoryName($ManifestPath)) -Force | Out-Null

$lubanDll = Join-Path $lubanRoot ".runtime/v$($toolchain.LUBAN_VERSION)/Luban/Luban.dll"
$arguments = @(
    $lubanDll,
    '-t', 'client',
    '-c', 'cs-bin',
    '-d', 'bin',
    '--conf', (Join-Path $lubanRoot 'Config/luban.conf'),
    '--validationFailAsError',
    '-x', "outputCodeDir=$OutputCodeDirectory",
    '-x', "outputDataDir=$OutputDataDirectory"
)

$originalRollForward = $env:DOTNET_ROLL_FORWARD
try {
    if ([string]::IsNullOrWhiteSpace($originalRollForward)) {
        $env:DOTNET_ROLL_FORWARD = 'Major'
    }
    & dotnet @arguments
    if ($LASTEXITCODE -ne 0) {
        throw "Luban 生成失败，退出码：$LASTEXITCODE"
    }
}
finally {
    if ($null -eq $originalRollForward) {
        Remove-Item Env:DOTNET_ROLL_FORWARD -ErrorAction SilentlyContinue
    }
    else {
        $env:DOTNET_ROLL_FORWARD = $originalRollForward
    }
}

$dataFingerprint = Get-TreeFingerprint -Root $OutputDataDirectory
$manifest = [ordered]@{
    schemaVersion = $package.schemaVersion
    dataVersion = $package.dataVersion
    minimumClientVersion = $package.minimumClientVersion
    generator = [ordered]@{
        name = 'Luban'
        version = $toolchain.LUBAN_VERSION
        commit = $toolchain.LUBAN_COMMIT
        archiveSha256 = $toolchain.LUBAN_ARCHIVE_SHA256
    }
    files = $dataFingerprint.Records
    contentHash = $dataFingerprint.Fingerprint
}
$manifestJson = $manifest | ConvertTo-Json -Depth 8
[System.IO.File]::WriteAllText($ManifestPath, $manifestJson + "`n", [System.Text.UTF8Encoding]::new($false))

Write-Host "Luban 代码输出：$OutputCodeDirectory"
Write-Host "Luban 数据输出：$OutputDataDirectory"
Write-Host "配置包清单：$ManifestPath"
Write-Host "配置数据内容哈希：$($dataFingerprint.Fingerprint)"

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Get-DirectoryRecords {
    param([Parameter(Mandatory)][string]$Root)

    $rootPath = [System.IO.Path]::GetFullPath($Root).TrimEnd([System.IO.Path]::DirectorySeparatorChar)
    $records = [ordered]@{}
    foreach ($file in Get-ChildItem -LiteralPath $rootPath -File -Recurse | Sort-Object FullName) {
        $relativePath = $file.FullName.Substring($rootPath.Length).TrimStart([System.IO.Path]::DirectorySeparatorChar).Replace('\', '/')
        $records[$relativePath] = [ordered]@{
            size = $file.Length
            sha256 = (Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        }
    }
    return $records
}

function Get-RecordsFingerprint {
    param([Parameter(Mandatory)][System.Collections.IDictionary]$Records)

    $text = [System.Text.StringBuilder]::new()
    foreach ($path in $Records.Keys) {
        $record = $Records[$path]
        [void]$text.Append($path).Append([char]0).Append($record.size).Append([char]0).Append($record.sha256).Append("`n")
    }
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $bytes = [System.Text.UTF8Encoding]::new($false).GetBytes($text.ToString())
        return ([System.BitConverter]::ToString($sha.ComputeHash($bytes))).Replace('-', '').ToLowerInvariant()
    }
    finally {
        $sha.Dispose()
    }
}

$lubanRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$verificationRoot = Join-Path $lubanRoot '.verification'
$runOne = Join-Path $verificationRoot 'run-1'
$runTwo = Join-Path $verificationRoot 'run-2'

$verificationRootPath = [System.IO.Path]::GetFullPath($verificationRoot).TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
foreach ($path in @($runOne, $runTwo)) {
    $fullPath = [System.IO.Path]::GetFullPath($path)
    if (-not $fullPath.StartsWith($verificationRootPath, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝清理验证目录之外的路径：$fullPath"
    }
    if (Test-Path -LiteralPath $fullPath) {
        Remove-Item -LiteralPath $fullPath -Recurse -Force
    }
}

& (Join-Path $PSScriptRoot 'Invoke-Luban.ps1') `
    -OutputCodeDirectory (Join-Path $runOne 'Code') `
    -OutputDataDirectory (Join-Path $runOne 'Data') `
    -ManifestPath (Join-Path $runOne 'ConfigPackageManifest.json')

& (Join-Path $PSScriptRoot 'Invoke-Luban.ps1') `
    -OutputCodeDirectory (Join-Path $runTwo 'Code') `
    -OutputDataDirectory (Join-Path $runTwo 'Data') `
    -ManifestPath (Join-Path $runTwo 'ConfigPackageManifest.json')

$recordsOne = Get-DirectoryRecords -Root $runOne
$recordsTwo = Get-DirectoryRecords -Root $runTwo
$jsonOne = $recordsOne | ConvertTo-Json -Depth 6 -Compress
$jsonTwo = $recordsTwo | ConvertTo-Json -Depth 6 -Compress
if ($jsonOne -cne $jsonTwo) {
    $allPaths = @($recordsOne.Keys + $recordsTwo.Keys | Sort-Object -Unique)
    $differences = foreach ($path in $allPaths) {
        $left = $recordsOne[$path]
        $right = $recordsTwo[$path]
        if (($null -eq $left) -or ($null -eq $right) -or ($left.sha256 -ne $right.sha256) -or ($left.size -ne $right.size)) {
            $path
        }
    }
    throw "Luban 连续两次生成结果不一致：$($differences -join ', ')"
}

$fingerprint = Get-RecordsFingerprint -Records $recordsOne
$report = [ordered]@{
    generatorVersion = '4.11.0'
    result = 'passed'
    fileCount = $recordsOne.Count
    outputFingerprint = $fingerprint
}
[System.IO.File]::WriteAllText(
    (Join-Path $verificationRoot 'last-report.json'),
    (($report | ConvertTo-Json -Depth 4) + "`n"),
    [System.Text.UTF8Encoding]::new($false))

Write-Host "Luban 双生成一致性验证通过。"
Write-Host "输出文件数：$($recordsOne.Count)"
Write-Host "完整输出指纹：$fingerprint"

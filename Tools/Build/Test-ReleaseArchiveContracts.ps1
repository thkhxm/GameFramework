[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$ciScript = Join-Path $resolvedProject 'Tools\CI\Invoke-FrameworkCI.ps1'
$pathContractScript = Join-Path $resolvedProject 'Tools\CI\FrameworkPathContracts.ps1'
if (-not (Test-Path -LiteralPath $ciScript -PathType Leaf)) {
    throw "发布归档契约缺少 CI 脚本：$ciScript。"
}
if (-not (Test-Path -LiteralPath $pathContractScript -PathType Leaf)) {
    throw "发布归档契约缺少跨平台路径实现：$pathContractScript。"
}
. $pathContractScript

$tokens = $null
$parseErrors = $null
[System.Management.Automation.Language.Parser]::ParseFile(
    $ciScript,
    [ref]$tokens,
    [ref]$parseErrors) | Out-Null
if (@($parseErrors).Count -ne 0) {
    throw "CI 脚本语法解析失败：$(@($parseErrors | ForEach-Object Message) -join '；')"
}

$source = Get-Content -LiteralPath $ciScript -Raw -Encoding UTF8
foreach ($requiredToken in @(
        "'BuildinCatalog.json'",
        "'BuildinCatalog.bytes'",
        '$builtinCatalogRelativePaths',
        'builtinCatalogCount = $builtinCatalogRelativePaths.Count',
        '$archivedPaths -cnotcontains $catalogRelativePath',
        'Get-SafeRelativePath',
        '$packageVersionRoot = if ($null -ne $preparedContentRoot)',
        '$builtinRoot = if ($null -ne $preparedContentRoot)',
        'Resources\SBP\$sbpTarget\$packageName\$PackageVersion',
        'Resources\Builtin\$packageName',
        'schemaVersion = 2')) {
    if (-not $source.Contains($requiredToken)) {
        throw "发布归档缺少六包 Builtin Catalog 闭包契约：$requiredToken。"
    }
}
if ($source -match '\.FullName\.Substring\(') {
    throw 'CI 仍在用平台相关 Substring/TrimStart 推导文件相对路径。'
}

if ($source -notmatch '(?s)foreach \(\$manifestName in @\(.{0,300}BuildinCatalog\.json.{0,200}BuildinCatalog\.bytes.{0,500}Copy-RequiredFile') {
    throw '发布归档没有把两份 BuildinCatalog 作为每包必需文件复制。'
}
if ($source -notmatch '(?s)\$versionText\s*=\s*\[IO\.File\]::ReadAllText\(.{0,300}\$versionText -cne \$PackageVersion') {
    throw '发布归档必须按 YooAsset 运行时语义精确比较 Builtin 版本原文。'
}
if ($source -notmatch '(?s)function Save-PreparedReleaseAndroidContent.{0,7000}Resources\\SBP.{0,2000}Resources\\Builtin.{0,3000}prepared-content\.json') {
    throw 'Android 第一段准备内容没有固化六包 SBP/Builtin 全闭包与逐文件摘要。'
}
if ($source -notmatch '(?s)\$packageVersionRoot = if \(\$null -ne \$preparedContentRoot\).{0,500}Resources\\SBP.{0,800}\$builtinRoot = if \(\$null -ne \$preparedContentRoot\).{0,400}Resources\\Builtin') {
    throw 'Android 第二段最终归档没有只从已复核的准备内容快照读取 SBP/Builtin。'
}

$catalogAssertionIndex = $source.IndexOf(
    '$archivedPaths -cnotcontains $catalogRelativePath',
    [StringComparison]::Ordinal)
$manifestIndex = $source.IndexOf('$archiveManifest = [ordered]@{', [StringComparison]::Ordinal)
$compressIndex = $source.IndexOf('Compress-Archive', [StringComparison]::Ordinal)
if ($catalogAssertionIndex -lt 0 -or
    $manifestIndex -le $catalogAssertionIndex -or
    $compressIndex -le $manifestIndex) {
    throw '发布归档必须在写 archive-manifest 和压缩前断言六包共十二份 Catalog 已进入暂存闭包。'
}

$temporaryBase = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$temporaryRoot = Join-Path `
    $temporaryBase `
    ('TGF-Path-Contract-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $temporaryRoot 'nested') -Force | Out-Null
try {
    $nestedFile = Join-Path (Join-Path $temporaryRoot 'nested') 'file.txt'
    Set-Content -LiteralPath $nestedFile -Value '路径契约' -Encoding utf8NoBOM
    $relative = Get-SafeRelativePath `
        -RootPath $temporaryRoot `
        -FullPath $nestedFile `
        -Description '路径契约正例'
    if ($relative -cne 'nested/file.txt') {
        throw "跨平台相对路径没有规范为正斜杠：$relative。"
    }

    $outside = Join-Path `
        ([IO.Path]::GetDirectoryName($temporaryRoot)) `
        ('outside-' + [Guid]::NewGuid().ToString('N'))
    foreach ($invalidPath in @($temporaryRoot, $outside)) {
        $rejected = $false
        try {
            Get-SafeRelativePath `
                -RootPath $temporaryRoot `
                -FullPath $invalidPath `
                -Description '路径契约负例' | Out-Null
        }
        catch {
            $rejected = $true
        }
        if (-not $rejected) {
            throw "跨平台相对路径错误接受根目录本身或越界目标：$invalidPath。"
        }
    }
}
finally {
    [void](Get-SafeRelativePath `
            -RootPath $temporaryBase `
            -FullPath $temporaryRoot `
            -Description '路径契约临时目录清理边界')
    Remove-Item -LiteralPath $temporaryRoot -Recurse -Force
}

Write-Output '[FRAMEWORK_RELEASE_ARCHIVE_CONTRACT_READY] 六包 SBP/Builtin Catalog 与归档清单闭包契约通过。'

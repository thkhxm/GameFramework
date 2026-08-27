[CmdletBinding()]
param(
    [switch]$Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Read-ToolchainValues {
    param([Parameter(Mandatory)][string]$Path)

    $values = @{}
    foreach ($line in Get-Content -LiteralPath $Path) {
        $trimmed = $line.Trim()
        if ($trimmed.Length -eq 0 -or $trimmed.StartsWith('#')) {
            continue
        }

        $parts = $trimmed.Split(@('='), 2)
        if ($parts.Count -ne 2) {
            throw "工具链清单行格式无效：$trimmed"
        }

        $values[$parts[0]] = $parts[1]
    }

    return $values
}

function Assert-FileIntegrity {
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][long]$ExpectedSize,
        [Parameter(Mandatory)][string]$ExpectedSha256
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        return $false
    }

    $file = Get-Item -LiteralPath $Path
    if ($file.Length -ne $ExpectedSize) {
        return $false
    }

    $actualHash = (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
    return $actualHash -eq $ExpectedSha256.ToLowerInvariant()
}

function Assert-SafeChildPath {
    param(
        [Parameter(Mandatory)][string]$Parent,
        [Parameter(Mandatory)][string]$Child
    )

    $comparison = if ($env:OS -eq 'Windows_NT') {
        [System.StringComparison]::OrdinalIgnoreCase
    }
    else {
        [System.StringComparison]::Ordinal
    }

    $separator = [System.IO.Path]::DirectorySeparatorChar
    $parentPath = [System.IO.Path]::GetFullPath($Parent).TrimEnd($separator) + $separator
    $childPath = [System.IO.Path]::GetFullPath($Child)
    if (-not $childPath.StartsWith($parentPath, $comparison)) {
        throw "拒绝操作 Luban 根目录之外的路径：$childPath"
    }
}

function Get-VerifiedFile {
    param(
        [Parameter(Mandatory)][string]$Url,
        [Parameter(Mandatory)][string]$Destination,
        [Parameter(Mandatory)][long]$ExpectedSize,
        [Parameter(Mandatory)][string]$ExpectedSha256,
        [switch]$AllowReplace
    )

    if (Assert-FileIntegrity -Path $Destination -ExpectedSize $ExpectedSize -ExpectedSha256 $ExpectedSha256) {
        Write-Host "已复用校验通过的文件：$Destination"
        return
    }

    if ((Test-Path -LiteralPath $Destination) -and -not $AllowReplace) {
        throw "缓存文件校验失败。请人工检查后使用 -Force 重新获取：$Destination"
    }

    $downloadPath = "$Destination.download"
    if (Test-Path -LiteralPath $downloadPath) {
        Remove-Item -LiteralPath $downloadPath -Force
    }

    Write-Host "正在下载固定版本文件：$Url"
    Invoke-WebRequest -Uri $Url -OutFile $downloadPath -UseBasicParsing
    if (-not (Assert-FileIntegrity -Path $downloadPath -ExpectedSize $ExpectedSize -ExpectedSha256 $ExpectedSha256)) {
        throw "下载文件的大小或 SHA-256 不符合清单：$Url"
    }

    Move-Item -LiteralPath $downloadPath -Destination $Destination -Force
}

function Get-UnixSevenZipAsset {
    param(
        [Parameter(Mandatory)][hashtable]$Values,
        [Parameter(Mandatory)][string]$Platform,
        [Parameter(Mandatory)][string]$Architecture
    )

    if ($Platform -eq 'MAC') {
        $prefix = 'SEVENZIP_MAC'
    }
    else {
        $architectureMap = @{
            X64   = 'X64'
            X86   = 'X86'
            Arm64 = 'ARM64'
            Arm   = 'ARM'
        }
        if (-not $architectureMap.ContainsKey($Architecture)) {
            throw "7-Zip 26.02 未配置当前处理器架构：$Architecture"
        }
        $prefix = "SEVENZIP_LINUX_$($architectureMap[$Architecture])"
    }

    return [pscustomobject]@{
        Url    = $Values["${prefix}_URL"]
        Size   = [long]$Values["${prefix}_SIZE"]
        Sha256 = $Values["${prefix}_SHA256"]
    }
}

$lubanRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$values = Read-ToolchainValues -Path (Join-Path $lubanRoot 'Config/toolchain.env')
$cacheDirectory = Join-Path $lubanRoot '.cache'
$runtimeRoot = Join-Path $lubanRoot '.runtime'
$runtimeDirectory = Join-Path $runtimeRoot "v$($values.LUBAN_VERSION)"
$lubanDll = Join-Path $runtimeDirectory 'Luban/Luban.dll'

New-Item -ItemType Directory -Path $cacheDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $runtimeRoot -Force | Out-Null

if (Assert-FileIntegrity -Path $lubanDll -ExpectedSize ([long]$values.LUBAN_DLL_SIZE) -ExpectedSha256 $values.LUBAN_DLL_SHA256) {
    Write-Host "Luban $($values.LUBAN_VERSION) 已安装且主程序校验通过：$lubanDll"
    return
}

if ((Test-Path -LiteralPath $runtimeDirectory) -and -not $Force) {
    throw "Luban 运行目录存在但校验失败。请人工检查后使用 -Force 重建：$runtimeDirectory"
}

$archive = Join-Path $cacheDirectory "Luban-v$($values.LUBAN_VERSION).7z"
Get-VerifiedFile `
    -Url $values.LUBAN_ARCHIVE_URL `
    -Destination $archive `
    -ExpectedSize ([long]$values.LUBAN_ARCHIVE_SIZE) `
    -ExpectedSha256 $values.LUBAN_ARCHIVE_SHA256 `
    -AllowReplace:$Force

$runningOnWindows = $env:OS -eq 'Windows_NT' -or $PSVersionTable.PSEdition -eq 'Desktop'
$runningOnMac = -not $runningOnWindows -and [System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform([System.Runtime.InteropServices.OSPlatform]::OSX)

if ($runningOnWindows) {
    $sevenZip = Join-Path $cacheDirectory "7zr-$($values.SEVENZIP_VERSION).exe"
    Get-VerifiedFile `
        -Url $values.SEVENZIP_WINDOWS_URL `
        -Destination $sevenZip `
        -ExpectedSize ([long]$values.SEVENZIP_WINDOWS_SIZE) `
        -ExpectedSha256 $values.SEVENZIP_WINDOWS_SHA256 `
        -AllowReplace:$Force
}
else {
    $platform = if ($runningOnMac) { 'MAC' } else { 'LINUX' }
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString()
    $asset = Get-UnixSevenZipAsset -Values $values -Platform $platform -Architecture $architecture
    $sevenZipArchive = Join-Path $cacheDirectory "7zip-$($values.SEVENZIP_VERSION)-$($platform.ToLowerInvariant())-$($architecture.ToLowerInvariant()).tar.xz"
    Get-VerifiedFile `
        -Url $asset.Url `
        -Destination $sevenZipArchive `
        -ExpectedSize $asset.Size `
        -ExpectedSha256 $asset.Sha256 `
        -AllowReplace:$Force

    $sevenZipDirectory = Join-Path $cacheDirectory "7zip-$($values.SEVENZIP_VERSION)-$($platform.ToLowerInvariant())-$($architecture.ToLowerInvariant())"
    $sevenZip = Join-Path $sevenZipDirectory '7zz'
    if (-not (Test-Path -LiteralPath $sevenZip -PathType Leaf)) {
        New-Item -ItemType Directory -Path $sevenZipDirectory -Force | Out-Null
        & tar -xJf $sevenZipArchive -C $sevenZipDirectory
        if ($LASTEXITCODE -ne 0) {
            throw "无法使用系统 tar 解压官方 7-Zip 工具，退出码：$LASTEXITCODE"
        }
        & chmod +x $sevenZip
        if ($LASTEXITCODE -ne 0) {
            throw "无法为 7zz 添加执行权限，退出码：$LASTEXITCODE"
        }
    }
}

$stagingDirectory = Join-Path $runtimeRoot ("v{0}.staging-{1}" -f $values.LUBAN_VERSION, [guid]::NewGuid().ToString('N'))
Assert-SafeChildPath -Parent $lubanRoot -Child $stagingDirectory
New-Item -ItemType Directory -Path $stagingDirectory | Out-Null

try {
    & $sevenZip x $archive "-o$stagingDirectory" -y
    if ($LASTEXITCODE -ne 0) {
        throw "Luban 发布包解压失败，退出码：$LASTEXITCODE"
    }

    $stagingDll = Join-Path $stagingDirectory 'Luban/Luban.dll'
    if (-not (Assert-FileIntegrity -Path $stagingDll -ExpectedSize ([long]$values.LUBAN_DLL_SIZE) -ExpectedSha256 $values.LUBAN_DLL_SHA256)) {
        throw "解压后的 Luban.dll 不符合固定版本清单。"
    }

    if (Test-Path -LiteralPath $runtimeDirectory) {
        Assert-SafeChildPath -Parent $lubanRoot -Child $runtimeDirectory
        Remove-Item -LiteralPath $runtimeDirectory -Recurse -Force
    }
    Move-Item -LiteralPath $stagingDirectory -Destination $runtimeDirectory
}
finally {
    if (Test-Path -LiteralPath $stagingDirectory) {
        Remove-Item -LiteralPath $stagingDirectory -Recurse -Force
    }
}

Write-Host "Luban $($values.LUBAN_VERSION) 已安装并完成完整性校验：$lubanDll"

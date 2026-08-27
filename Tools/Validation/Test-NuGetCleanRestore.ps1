[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path,

    [switch]$RestoreOnly
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Assert-PathInsideRoot {
    param(
        [Parameter(Mandatory = $true)]
        [string]$CandidatePath,

        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $candidate = [IO.Path]::GetFullPath($CandidatePath).TrimEnd('\')
    $root = [IO.Path]::GetFullPath($RootPath).TrimEnd('\')
    $prefix = $root + [IO.Path]::DirectorySeparatorChar
    if (-not $candidate.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "$Description 不在允许范围内：$candidate。"
    }

    return $candidate
}

function Invoke-DotNetChecked {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$Arguments,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    & dotnet @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw "$Description 失败，退出码为 $LASTEXITCODE。"
    }
}

$projectRoot = (Resolve-Path -LiteralPath $ProjectPath).Path.TrimEnd('\')
$assetsRoot = (Resolve-Path -LiteralPath (Join-Path $projectRoot 'Assets')).Path.TrimEnd('\')
$packagesPath = Assert-PathInsideRoot `
    -CandidatePath (Join-Path $assetsRoot 'Packages') `
    -RootPath $assetsRoot `
    -Description 'NuGet 包目录'
$tempRoot = Assert-PathInsideRoot `
    -CandidatePath (Join-Path $projectRoot 'Temp') `
    -RootPath $projectRoot `
    -Description 'NuGet 临时目录'
New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null

$backupRoot = $null
$backupPackagesPath = $null
$packagesPathExists = Test-Path -LiteralPath $packagesPath
$hadExistingPackages = Test-Path -LiteralPath $packagesPath -PathType Container
if ($packagesPathExists -and -not $hadExistingPackages) {
    throw "NuGet 包路径已存在但不是目录：$packagesPath。"
}

if (-not $RestoreOnly -and $hadExistingPackages) {
    $backupRoot = Assert-PathInsideRoot `
        -CandidatePath (Join-Path $tempRoot ("NuGetCleanRestoreBackup-" + [Guid]::NewGuid().ToString('N'))) `
        -RootPath $tempRoot `
        -Description 'NuGet 备份目录'
    New-Item -ItemType Directory -Path $backupRoot | Out-Null
    $backupPackagesPath = Join-Path $backupRoot 'Packages'
    Move-Item -LiteralPath $packagesPath -Destination $backupPackagesPath
}

$previousRollForward = $env:DOTNET_ROLL_FORWARD
try {
    # NuGetForUnity 4.5.0 的本地工具以 .NET 9 启动；允许在只安装更高运行时的构建机上跨主版本运行。
    $env:DOTNET_ROLL_FORWARD = 'Major'
    Push-Location $projectRoot
    try {
        Invoke-DotNetChecked -Arguments @('tool', 'restore') -Description '恢复锁定的 NuGetForUnity 本地工具'
        Invoke-DotNetChecked `
            -Arguments @('nugetforunity', 'restore', $projectRoot) `
            -Description 'NuGetForUnity 依赖恢复'
    }
    finally {
        Pop-Location
    }

    $requiredPackageFolders = @(
        'Google.Protobuf.3.36.0',
        'MessagePack.3.1.7',
        'MessagePack.Annotations.3.1.7',
        'MessagePackAnalyzer.3.1.7',
        'Microsoft.NET.StringTools.17.11.4'
    )

    foreach ($folderName in $requiredPackageFolders) {
        $restoredPath = Join-Path $packagesPath $folderName
        if (-not (Test-Path -LiteralPath $restoredPath -PathType Container)) {
            throw "NuGetForUnity 恢复缺少锁定依赖目录：$folderName。"
        }
    }
}
catch {
    if (-not $RestoreOnly -and $hadExistingPackages) {
        if (Test-Path -LiteralPath $packagesPath -PathType Container) {
            $failedRestorePath = Join-Path $backupRoot 'FailedRestore'
            Move-Item -LiteralPath $packagesPath -Destination $failedRestorePath
        }

        if (-not (Test-Path -LiteralPath $backupPackagesPath -PathType Container)) {
            throw "NuGet 恢复失败，且原依赖备份不存在：$backupPackagesPath。原始错误：$($_.Exception.Message)"
        }

        Move-Item -LiteralPath $backupPackagesPath -Destination $packagesPath
    }
    elseif (-not $RestoreOnly -and -not $hadExistingPackages -and
        (Test-Path -LiteralPath $packagesPath -PathType Container)) {
        $backupRoot = Assert-PathInsideRoot `
            -CandidatePath (Join-Path $tempRoot ("NuGetCleanRestoreFailed-" + [Guid]::NewGuid().ToString('N'))) `
            -RootPath $tempRoot `
            -Description 'NuGet 失败证据目录'
        Move-Item -LiteralPath $packagesPath -Destination $backupRoot
    }

    throw
}
finally {
    if ([string]::IsNullOrEmpty($previousRollForward)) {
        Remove-Item Env:DOTNET_ROLL_FORWARD -ErrorAction SilentlyContinue
    }
    else {
        $env:DOTNET_ROLL_FORWARD = $previousRollForward
    }
}

if ($null -ne $backupRoot -and (Test-Path -LiteralPath $backupRoot -PathType Container)) {
    $resolvedBackupRoot = (Resolve-Path -LiteralPath $backupRoot).Path
    $requiredBackupPrefix = [IO.Path]::GetFullPath(
        (Join-Path $tempRoot 'NuGetCleanRestoreBackup-'))
    if (-not $resolvedBackupRoot.StartsWith(
            $requiredBackupPrefix,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "拒绝清理非预期的 NuGet 备份目录：$resolvedBackupRoot。"
    }

    Remove-Item -LiteralPath $resolvedBackupRoot -Recurse -Force
}

$mode = if ($RestoreOnly) { 'restore-only' } else { 'clean-restore' }
Write-Output "[NUGET_CLEAN_RESTORE_READY] mode=$mode packages=$packagesPath"

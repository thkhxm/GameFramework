[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..\..")).Path
)

$ErrorActionPreference = "Stop"

$projectRoot = (Resolve-Path -LiteralPath $ProjectPath).Path.TrimEnd("\")
$assetsRoot = (Resolve-Path -LiteralPath (Join-Path $projectRoot "Assets")).Path
$packagesPath = [IO.Path]::GetFullPath((Join-Path $assetsRoot "Packages"))
$resolvedPackagesPath = (Resolve-Path -LiteralPath $packagesPath).Path

if ($resolvedPackagesPath -ne $packagesPath -or -not $resolvedPackagesPath.StartsWith($assetsRoot, [StringComparison]::OrdinalIgnoreCase))
{
    throw "NuGet 包目录不在预期的 Assets 范围内：$resolvedPackagesPath"
}

$tempRoot = [IO.Path]::GetFullPath((Join-Path $projectRoot "Temp"))
New-Item -ItemType Directory -Force -Path $tempRoot | Out-Null
$backupRoot = Join-Path $tempRoot ("NuGetCleanRestoreBackup-" + [Guid]::NewGuid().ToString("N"))
New-Item -ItemType Directory -Path $backupRoot | Out-Null
$backupPackagesPath = Join-Path $backupRoot "Packages"

Move-Item -LiteralPath $resolvedPackagesPath -Destination $backupPackagesPath
$previousRollForward = $env:DOTNET_ROLL_FORWARD

try
{
    # NuGetForUnity 4.5.0 的本地工具以 .NET 9 启动；允许在只安装更高运行时的构建机上跨主版本运行。
    $env:DOTNET_ROLL_FORWARD = "Major"
    & dotnet nugetforunity restore $projectRoot
    if ($LASTEXITCODE -ne 0)
    {
        throw "NuGetForUnity 干净还原失败，退出码为 $LASTEXITCODE。"
    }

    $requiredPackageFolders = @(
        "MessagePack.3.1.7",
        "MessagePack.Annotations.3.1.7",
        "MessagePackAnalyzer.3.1.7",
        "Microsoft.NET.StringTools.17.11.4"
    )

    foreach ($folderName in $requiredPackageFolders)
    {
        $restoredPath = Join-Path $packagesPath $folderName
        if (-not (Test-Path -LiteralPath $restoredPath))
        {
            throw "NuGetForUnity 干净还原缺少依赖目录：$folderName"
        }
    }
}
catch
{
    if (Test-Path -LiteralPath $packagesPath)
    {
        $failedRestorePath = Join-Path $backupRoot "FailedRestore"
        Move-Item -LiteralPath $packagesPath -Destination $failedRestorePath
    }

    Move-Item -LiteralPath $backupPackagesPath -Destination $packagesPath
    throw
}
finally
{
    if ([string]::IsNullOrEmpty($previousRollForward))
    {
        Remove-Item Env:DOTNET_ROLL_FORWARD -ErrorAction SilentlyContinue
    }
    else
    {
        $env:DOTNET_ROLL_FORWARD = $previousRollForward
    }
}

$resolvedBackupRoot = (Resolve-Path -LiteralPath $backupRoot).Path
$requiredBackupPrefix = Join-Path $tempRoot "NuGetCleanRestoreBackup-"
if (-not $resolvedBackupRoot.StartsWith($requiredBackupPrefix, [StringComparison]::OrdinalIgnoreCase))
{
    throw "拒绝清理非预期的 NuGet 备份目录：$resolvedBackupRoot"
}

Remove-Item -LiteralPath $resolvedBackupRoot -Recurse -Force
Write-Output "NuGetForUnity 干净还原验证通过。"

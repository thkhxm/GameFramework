[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$frameworkBuildScript = Join-Path $resolvedProject 'Tools\Build\Invoke-FrameworkBuild.ps1'
$yooAssetBuildScript = Join-Path $resolvedProject 'Tools\YooAsset\Invoke-BuildPackages.ps1'
$frameworkCiScript = Join-Path $resolvedProject 'Tools\CI\Invoke-FrameworkCI.ps1'
$workflowGateScript = Join-Path $resolvedProject 'Tools\CI\Invoke-FrameworkWorkflowGate.ps1'
$workflowGateFunction = Join-Path $resolvedProject 'Tools\CI\FrameworkWorkflowGate.ps1'
$buildCommandSource = Join-Path $resolvedProject 'Assets\Game\Editor\Build\FrameworkBuildCommand.cs'
$stage3BuildGateSource = Join-Path $resolvedProject 'Assets\Game\Editor\Stage3\Stage3YooAssetBuildGate.cs'

function Assert-PowerShellScriptParses {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "包版本契约缺少 PowerShell 脚本：$Path。"
    }

    $tokens = $null
    $parseErrors = $null
    [System.Management.Automation.Language.Parser]::ParseFile(
        $Path,
        [ref]$tokens,
        [ref]$parseErrors) | Out-Null
    if (@($parseErrors).Count -ne 0) {
        $messages = @($parseErrors | ForEach-Object { $_.Message }) -join '；'
        throw "PowerShell 脚本语法解析失败：$Path；$messages"
    }
}

function Invoke-InvalidPackageVersionBindingContract {
    param(
        [Parameter(Mandatory = $true)][string]$ScriptPath,
        [Parameter(Mandatory = $true)][string]$InvalidVersion,
        [string[]]$AdditionalArguments = @()
    )

    $pwshPath = [Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $pwshPath
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', $ScriptPath) +
        $AdditionalArguments + @('-PackageVersion', $InvalidVersion)) {
        $startInfo.ArgumentList.Add($argument)
    }

    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $startInfo
    try {
        if (-not $process.Start()) {
            throw "无法启动包版本参数绑定子进程：$ScriptPath。"
        }
        $standardOutput = $process.StandardOutput.ReadToEnd()
        $standardError = $process.StandardError.ReadToEnd()
        $process.WaitForExit()
        $combinedOutput = $standardOutput + [Environment]::NewLine + $standardError
        if ($process.ExitCode -eq 0) {
            throw "非法 PackageVersion '$InvalidVersion' 未在参数绑定阶段失败：$ScriptPath。"
        }
        $bindingErrorPattern =
            '(?is)(Cannot validate argument on parameter [''"]?PackageVersion|' +
            '无法验证参数[^\r\n]*PackageVersion)'
        if ($combinedOutput -notmatch $bindingErrorPattern) {
            throw (
                "非法 PackageVersion '$InvalidVersion' 虽失败，但缺少参数绑定验证证据：" +
                "$ScriptPath。")
        }
    }
    finally {
        $process.Dispose()
    }
}

function Read-RequiredSource {
    param([Parameter(Mandatory = $true)][string]$Path)

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf)) {
        throw "包版本契约缺少源码：$Path。"
    }
    return Get-Content -LiteralPath $Path -Raw -Encoding UTF8
}

Assert-PowerShellScriptParses -Path $frameworkBuildScript
Assert-PowerShellScriptParses -Path $yooAssetBuildScript
Assert-PowerShellScriptParses -Path $frameworkCiScript
Assert-PowerShellScriptParses -Path $workflowGateScript
Assert-PowerShellScriptParses -Path $workflowGateFunction

$invalidVersions = @('.', '..', '../escape', 'CON', 'con.txt', 'version-', "valid`n")
foreach ($invalidVersion in $invalidVersions) {
    Invoke-InvalidPackageVersionBindingContract `
        -ScriptPath $frameworkBuildScript `
        -InvalidVersion $invalidVersion `
        -AdditionalArguments @('-ProfileId', 'development-windows')
    Invoke-InvalidPackageVersionBindingContract `
        -ScriptPath $yooAssetBuildScript `
        -InvalidVersion $invalidVersion
    Invoke-InvalidPackageVersionBindingContract `
        -ScriptPath $frameworkCiScript `
        -InvalidVersion $invalidVersion
    Invoke-InvalidPackageVersionBindingContract `
        -ScriptPath $workflowGateScript `
        -InvalidVersion $invalidVersion `
        -AdditionalArguments @(
            '-ProfileId', 'development-windows',
            '-RequiredNodeMajor', '20',
            '-ExpectedSourceRevision', ('0' * 40))
}

$workflowGateFunctionText = Read-RequiredSource -Path $workflowGateFunction
foreach ($requiredContract in @(
        '[ValidateLength(1, 128)]',
        "[ValidatePattern('^[A-Za-z0-9](?:[A-Za-z0-9._-]{0,126}[A-Za-z0-9])?\z')]",
        "'^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$'")) {
    if (-not $workflowGateFunctionText.Contains($requiredContract)) {
        throw "FrameworkWorkflowGate 函数入口缺少安全 PackageVersion 契约：$requiredContract。"
    }
}

$frameworkBuildText = Read-RequiredSource -Path $frameworkBuildScript
$compatibilityBindingPattern = [regex]::new(
    '(?s)FrameworkReleaseCompatibilityValidator\.ValidateForCli''.{0,800}' +
    '''-stage3PackageVersion''\s*,\s*\$PackageVersion')
$playerBindingPattern = [regex]::new(
    '(?s)FrameworkBuildCommand\.BuildFromCli''.{0,800}' +
    '''-stage3PackageVersion''\s*,\s*\$PackageVersion')
if (-not $compatibilityBindingPattern.IsMatch($frameworkBuildText)) {
    throw 'Framework 构建脚本未把 PackageVersion 绑定到相容性校验的 -stage3PackageVersion。'
}
if (-not $playerBindingPattern.IsMatch($frameworkBuildText)) {
    throw 'Framework 构建脚本未把 PackageVersion 绑定到 Player 构建的 -stage3PackageVersion。'
}

$buildCommandText = Read-RequiredSource -Path $buildCommandSource
if ($buildCommandText -notmatch '(?s)requestedPackageVersion\s*=.{0,300}RequireSafePackageVersion\s*\(') {
    throw 'FrameworkBuildCommand 未通过 RequireSafePackageVersion 取得请求包版本。'
}

$stage3BuildGateText = Read-RequiredSource -Path $stage3BuildGateSource
$sbpMethodStart = $stage3BuildGateText.IndexOf(
    'public static void BuildAllSbp(string version, bool includeSymbols)',
    [StringComparison]::Ordinal)
$sbpMethodEnd = $stage3BuildGateText.IndexOf(
    'public static string BuildEditorSimulatePackage',
    [Math]::Max(0, $sbpMethodStart),
    [StringComparison]::Ordinal)
if ($sbpMethodStart -lt 0 -or $sbpMethodEnd -le $sbpMethodStart) {
    throw '无法定位 Stage3 BuildAllSbp 方法进行版本验证顺序检查。'
}
$sbpMethodText = $stage3BuildGateText.Substring(
    $sbpMethodStart,
    $sbpMethodEnd - $sbpMethodStart)
$validateIndex = $sbpMethodText.IndexOf('ValidateVersion(version);', [StringComparison]::Ordinal)
$writeBoundaryIndex = $sbpMethodText.IndexOf(
    'PrepareAllPackageWriteBoundaries(version, SbpOutputRoot, true);',
    [StringComparison]::Ordinal)
$hybridClrIndex = $sbpMethodText.IndexOf(
    'Stage3HybridClrGate.ValidateInstallation();',
    [StringComparison]::Ordinal)
$generatorIndex = $sbpMethodText.IndexOf(
    'Stage3YooAssetProjectGenerator.Generate();',
    [StringComparison]::Ordinal)
if ($validateIndex -lt 0 -or
    $writeBoundaryIndex -lt 0 -or
    $hybridClrIndex -lt 0 -or
    $generatorIndex -lt 0 -or
    $validateIndex -ge $writeBoundaryIndex -or
    $writeBoundaryIndex -ge $hybridClrIndex -or
    $writeBoundaryIndex -ge $generatorIndex) {
    throw 'Stage3 BuildAllSbp 必须先验证 PackageVersion 和全部写入边界，再执行 HybridCLR 校验与项目生成。'
}

Write-Output '[FRAMEWORK_PACKAGE_VERSION_CONTRACT_READY] 包版本参数绑定、传递与早期验证契约通过。'

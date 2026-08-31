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
$dotweenLocalValidatorScript = Join-Path `
    $resolvedProject `
    'Tools\Validation\Test-DOTweenProLocalPackage.ps1'
$dotweenProvisioningScript = Join-Path `
    $resolvedProject `
    'Tools\DOTween\Invoke-DOTweenProProvisioning.ps1'
$dotweenCaptureScript = Join-Path `
    $resolvedProject `
    'Tools\DOTween\Capture-DOTweenProConfiguredPackage.ps1'
$hybridClrGenerateAllScript = Join-Path `
    $resolvedProject `
    'Tools\HybridCLR\Invoke-GenerateAll.ps1'
$dotweenLockPath = Join-Path `
    $resolvedProject `
    'Tools\Validation\DOTweenProLocalPackage.lock.json'
$presentationTweenContractSource = Join-Path `
    $resolvedProject `
    'Assets\Game\AOT\Presentation\Effects\PresentationTweenContracts.cs'
$projectSettingsPath = Join-Path $resolvedProject 'ProjectSettings\ProjectSettings.asset'
$gitIgnorePath = Join-Path $resolvedProject '.gitignore'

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
Assert-PowerShellScriptParses -Path $dotweenLocalValidatorScript
Assert-PowerShellScriptParses -Path $dotweenProvisioningScript
Assert-PowerShellScriptParses -Path $dotweenCaptureScript
Assert-PowerShellScriptParses -Path $hybridClrGenerateAllScript

if (-not (Test-Path -LiteralPath $dotweenLockPath -PathType Leaf)) {
    throw "DOTween Pro 本机锁定清单不存在：$dotweenLockPath。"
}
$dotweenLock = Get-Content -LiteralPath $dotweenLockPath -Raw -Encoding UTF8 |
    ConvertFrom-Json -Depth 8
if ([string]$dotweenLock.schemaVersion -cne '1' -or
    [string]$dotweenLock.packageName -cne 'DOTween Pro' -or
    [long]$dotweenLock.assetStoreProductId -ne 32416 -or
    [string]$dotweenLock.installRoot -cne 'Assets/Plugins/Demigiant' -or
    [string]$dotweenLock.packageSha256 -notmatch '^[0-9a-f]{64}$' -or
    [long]$dotweenLock.packageLength -le 0) {
    throw 'DOTween Pro 本机锁定清单的 schema、产品、安装根或原包身份无效。'
}

$presentationTweenContract = Read-RequiredSource -Path $presentationTweenContractSource
$coreVersionMatch = [regex]::Match(
    $presentationTweenContract,
    'RequiredCoreVersion\s*=\s*"(?<version>[^"]+)"')
$proVersionMatch = [regex]::Match(
    $presentationTweenContract,
    'RequiredProVersion\s*=\s*"(?<version>[^"]+)"')
if (-not $coreVersionMatch.Success -or
    -not $proVersionMatch.Success -or
    $coreVersionMatch.Groups['version'].Value -cne [string]$dotweenLock.coreVersion -or
    $proVersionMatch.Groups['version'].Value -cne [string]$dotweenLock.proVersion) {
    throw 'DOTween Pro 本机锁定版本与商业 Tween 门禁要求不一致。'
}

$installedDotweenFiles = @($dotweenLock.installedFiles)
$installedDotweenPaths = @($installedDotweenFiles | ForEach-Object { [string]$_.path })
if ($installedDotweenFiles.Count -ne 357 -or
    [long]$dotweenLock.installRootMeta.length -le 0 -or
    [string]$dotweenLock.installRootMeta.sha256 -notmatch '^[0-9a-f]{64}$' -or
    @($installedDotweenPaths | Select-Object -Unique).Count -ne $installedDotweenPaths.Count) {
    throw 'DOTween Pro 本机锁定清单必须包含完整根元数据和 357 个互不重复的安装文件。'
}
$resolvedDotweenInstallRoot = [IO.Path]::GetFullPath(
    (Join-Path $resolvedProject ([string]$dotweenLock.installRoot))).
    TrimEnd(
        [IO.Path]::DirectorySeparatorChar,
        [IO.Path]::AltDirectorySeparatorChar)
$resolvedDotweenInstallPrefix =
    $resolvedDotweenInstallRoot + [IO.Path]::DirectorySeparatorChar
foreach ($record in $installedDotweenFiles) {
    $relativePath = [string]$record.path
    $normalizedRelativePath = $relativePath.Replace([char]'\', [char]'/')
    $resolvedLockedPath = [IO.Path]::GetFullPath(
        (Join-Path $resolvedDotweenInstallRoot $normalizedRelativePath))
    if ([string]::IsNullOrWhiteSpace($relativePath) -or
        [IO.Path]::IsPathRooted($relativePath) -or
        $relativePath.IndexOf([char]'\') -ge 0 -or
        $normalizedRelativePath -match '(^|/)\.\.(/|$)' -or
        -not $resolvedLockedPath.StartsWith(
            $resolvedDotweenInstallPrefix,
            [StringComparison]::OrdinalIgnoreCase) -or
        [long]$record.length -le 0 -or
        [string]$record.sha256 -notmatch '^[0-9a-f]{64}$') {
        throw "DOTween Pro 本机安装文件记录无效：$relativePath。"
    }
}

$gitIgnoreLines = @(Get-Content -LiteralPath $gitIgnorePath -Encoding UTF8)
foreach ($requiredIgnoreRule in @(
        '/Assets/Plugins/Demigiant/',
        '/Assets/Plugins/Demigiant.meta')) {
    if ($gitIgnoreLines -cnotcontains $requiredIgnoreRule) {
        throw "公开仓库缺少 DOTween Pro 精确忽略规则：$requiredIgnoreRule。"
    }
}

$trackedPaidAssetArguments = @(
    '-C',
    $resolvedProject,
    'ls-files',
    '--',
    'Assets/Plugins/Demigiant',
    'Assets/Plugins/Demigiant.meta'
)
$trackedPaidAssets = @(& git @trackedPaidAssetArguments)
if ($LASTEXITCODE -ne 0) {
    throw '无法验证 DOTween Pro 付费本体的 Git 跟踪状态。'
}
if ($trackedPaidAssets.Count -ne 0) {
    throw "公开仓库不得跟踪 DOTween Pro 付费本体：$($trackedPaidAssets -join '；')。"
}

$projectSettings = Read-RequiredSource -Path $projectSettingsPath
foreach ($forbiddenSymbol in @(
        'DOTWEEN',
        'UNITASK_DOTWEEN_SUPPORT',
        'TGF_DOTWEEN_LICENSED_VALIDATED')) {
    if ($projectSettings -match "(?<![A-Za-z0-9_])$forbiddenSymbol(?![A-Za-z0-9_])") {
        throw "公开项目设置不得携带本机授权资产符号：$forbiddenSymbol。"
    }
}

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
$hybridClrGenerateAllText = Read-RequiredSource -Path $hybridClrGenerateAllScript
$dotweenProvisioningText = Read-RequiredSource -Path $dotweenProvisioningScript
$dotweenImportIndex = $dotweenProvisioningText.IndexOf(
    "'-importPackage'",
    [StringComparison]::Ordinal)
$dotweenActivationIndex = $dotweenProvisioningText.IndexOf(
    'ActivateConfiguredForCli',
    [StringComparison]::Ordinal)
if ($dotweenImportIndex -lt 0 `
    -or $dotweenActivationIndex -le $dotweenImportIndex `
    -or $dotweenProvisioningText.Contains(
        'ImportConfiguredForCli',
        [StringComparison]::Ordinal) `
    -or $dotweenProvisioningText -notmatch
        '(?s)ReadAllBytes\(\$projectSettingsPath\).{0,1600}finally\s*\{.{0,400}WriteAllBytes\(\$projectSettingsPath') {
    throw 'DOTween Pro 自动供给必须使用 Unity -importPackage，并在激活前原样恢复 ProjectSettings 字节。'
}
$provisionIndex = $hybridClrGenerateAllText.IndexOf(
    'Invoke-DOTweenProProvisioning.ps1',
    [StringComparison]::Ordinal)
$generateAllUnityIndex = $hybridClrGenerateAllText.IndexOf(
    '$UnityCommand run $resolvedProject',
    [StringComparison]::Ordinal)
if ($provisionIndex -lt 0 `
    -or $generateAllUnityIndex -le $provisionIndex `
    -or $hybridClrGenerateAllText -notmatch
        "\[FRAMEWORK_DOTWEEN_PROVISIONING_READY\]|Invoke-DOTweenProProvisioning") {
    throw 'HybridCLR Generate All 必须先完成 DOTween Pro 本机自动供给，再启动生成 Unity 进程。'
}
if ($frameworkBuildText -notmatch
    '(?s)DOTweenProConfiguredPackagePath.{0,12000}Invoke-GenerateAll\.ps1.{0,1600}DOTweenProConfiguredPackagePath') {
    throw 'Framework 构建入口未把显式 DOTween Pro 本机配置包路径传递到 Generate All。'
}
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

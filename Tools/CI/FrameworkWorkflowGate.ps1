function Assert-FrameworkWorkflowGateResult {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyCollection()]
        [AllowEmptyString()]
        [string[]]$OutputLines,

        [Parameter(Mandatory = $true)]
        [int]$ExitCode,

        [Parameter(Mandatory = $true)]
        [ValidateSet('Complete', 'Partial')]
        [string]$ExpectedCompletion,

        [Parameter(Mandatory = $true)]
        [ValidateSet(
            'development-windows',
            'release-windows',
            'development-android',
            'release-android',
            'release-ios',
            'webgl-minigame')]
        [string]$ProfileId
    )

    if ($ExpectedCompletion -cnotin @('Complete', 'Partial')) {
        throw "ExpectedCompletion 必须使用规范大小写 Complete 或 Partial，实际：$ExpectedCompletion。"
    }
    if ($ProfileId -cnotin @(
            'development-windows',
            'release-windows',
            'development-android',
            'release-android',
            'release-ios',
            'webgl-minigame')) {
        throw "ProfileId 必须使用规范大小写，实际：$ProfileId。"
    }

    $completeMarkerLines = @($OutputLines | Where-Object {
            [string]$_ -cmatch '^\[FRAMEWORK_CI_READY\](?:\s|$)'
        })
    $partialMarkerLines = @($OutputLines | Where-Object {
            [string]$_ -cmatch '^\[FRAMEWORK_CI_PARTIAL_READY\](?:\s|$)'
        })
    $escapedProfileId = [Regex]::Escape($ProfileId)
    $profileTargets = @{
        'development-windows' = 'Windows'
        'release-windows' = 'Windows'
        'development-android' = 'Android'
        'release-android' = 'Android'
        'release-ios' = 'iOS'
        'webgl-minigame' = 'WebGL'
    }
    $escapedTarget = [Regex]::Escape([string]$profileTargets[$ProfileId])
    $matchingCompleteMarkerCount = @($completeMarkerLines | Where-Object {
            [string]$_ -cmatch "^\[FRAMEWORK_CI_READY\]\s+profile=$escapedProfileId\s+target=$escapedTarget(?:\s|$)"
        }).Count
    $matchingPartialMarkerCount = @($partialMarkerLines | Where-Object {
            [string]$_ -cmatch "^\[FRAMEWORK_CI_PARTIAL_READY\]\s+profile=$escapedProfileId\s+target=$escapedTarget(?:\s|$)"
        }).Count
    $completeMarkerCount = $completeMarkerLines.Count
    $partialMarkerCount = $partialMarkerLines.Count

    if ($ExitCode -ne 0) {
        throw "框架 CI 子进程失败，退出码：$ExitCode。"
    }

    if ($ExpectedCompletion -ceq 'Complete') {
        if ($completeMarkerCount -ne 1 -or
            $matchingCompleteMarkerCount -ne 1 -or
            $partialMarkerCount -ne 0) {
            throw (
                '完整工作流门禁必须且只能输出一次匹配 ProfileId 的完整成功标记，且不得输出部分成功标记；' +
                "实际完整标记：$completeMarkerCount，匹配身份：$matchingCompleteMarkerCount，" +
                "部分标记：$partialMarkerCount。")
        }

        return
    }

    if ($partialMarkerCount -ne 1 -or
        $matchingPartialMarkerCount -ne 1 -or
        $completeMarkerCount -ne 0) {
        throw (
            '部分工作流门禁必须且只能输出一次匹配 ProfileId 的部分成功标记，且不得输出完整成功标记；' +
            "实际部分标记：$partialMarkerCount，匹配身份：$matchingPartialMarkerCount，" +
            "完整标记：$completeMarkerCount。")
    }
}

function Invoke-FrameworkWorkflowGate {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [ValidateSet(
            'development-windows',
            'release-windows',
            'development-android',
            'release-android',
            'release-ios',
            'webgl-minigame')]
        [string]$ProfileId,

        [Parameter(Mandatory = $true)]
        [ValidateRange(1, 99)]
        [int]$RequiredNodeMajor,

        [Parameter(Mandatory = $true)]
        [ValidateLength(1, 128)]
        [ValidatePattern('^[A-Za-z0-9](?:[A-Za-z0-9._-]{0,126}[A-Za-z0-9])?\z')]
        [ValidateScript({
            $stem = ($_ -split '\.', 2)[0]
            if ($stem -match '^(?i:CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])$') {
                throw 'PackageVersion 不能使用 Windows 设备保留名。'
            }
            $true
        })]
        [string]$PackageVersion,

        [Parameter(Mandatory = $true)]
        [ValidatePattern('^[0-9a-f]{40}$')]
        [string]$ExpectedSourceRevision,

        [switch]$RunNuGetCleanRestore,

        [switch]$RunNetworkIntegration,

        [switch]$RunStage7WindowsPlayerCapture,

        [switch]$RunStage3SamePlayerDemo,

        [switch]$CleanAndroidInstall,

        [switch]$SkipArchive,

        [switch]$ArchiveExistingBuild,

        [switch]$RequireComplete,

        [switch]$RequirePlatformSmoke,

        [Parameter(Mandatory = $true)]
        [ValidateSet('Complete', 'Partial')]
        [string]$ExpectedCompletion
    )

    if ($ExpectedCompletion -cnotin @('Complete', 'Partial')) {
        throw "ExpectedCompletion 必须使用规范大小写 Complete 或 Partial，实际：$ExpectedCompletion。"
    }
    if ($ProfileId -cnotin @(
            'development-windows',
            'release-windows',
            'development-android',
            'release-android',
            'release-ios',
            'webgl-minigame')) {
        throw "ProfileId 必须使用规范大小写，实际：$ProfileId。"
    }
    if ($ExpectedSourceRevision -cnotmatch '^[0-9a-f]{40}$') {
        throw 'ExpectedSourceRevision 必须是规范小写的 40 位 Git 提交 SHA。'
    }

    if ($ExpectedCompletion -ceq 'Partial' -and -not $SkipArchive) {
        throw '部分工作流门禁必须显式传入 -SkipArchive。'
    }
    if ($ExpectedCompletion -ceq 'Partial' -and $ProfileId -cne 'release-android') {
        throw '只有 release-android 发布内容准备链允许返回部分完成。'
    }
    if ($ExpectedCompletion -ceq 'Complete' -and $SkipArchive) {
        throw '完整工作流门禁不得传入 -SkipArchive。'
    }
    if ($ExpectedCompletion -ceq 'Partial' -and $RequireComplete) {
        throw '部分工作流门禁不得传入 -RequireComplete。'
    }

    $allowedGitEnvironmentNames = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    [void]$allowedGitEnvironmentNames.Add('GIT_PAGER')
    [void]$allowedGitEnvironmentNames.Add('GIT_TERMINAL_PROMPT')
    $forbiddenGitEnvironmentNames = @(Get-ChildItem Env: | Where-Object {
            $_.Name -like 'GIT_*' -and
            -not $allowedGitEnvironmentNames.Contains($_.Name) -and
            -not ($_.Name -ieq 'GIT_OPTIONAL_LOCKS' -and [string]$_.Value -ceq '0')
        } | ForEach-Object { $_.Name } | Sort-Object -Unique)
    if ($forbiddenGitEnvironmentNames.Count -ne 0) {
        throw (
            '工作流门禁拒绝可能重定向仓库、索引、对象、配置或 Git 子程序的环境变量：' +
            ($forbiddenGitEnvironmentNames -join ', ') + '。')
    }

    $gitExecutable = $null
    if ($IsWindows) {
        $programFilesRoot = [Environment]::GetFolderPath(
            [Environment+SpecialFolder]::ProgramFiles)
        $trustedGitCandidates = @(
            (Join-Path $programFilesRoot 'Git\cmd\git.exe'),
            (Join-Path $programFilesRoot 'Git\bin\git.exe'))
        $trustedGitEvidence = $null
        foreach ($candidate in $trustedGitCandidates) {
            if (-not (Test-Path -LiteralPath $candidate -PathType Leaf)) {
                continue
            }
            $signature = Get-AuthenticodeSignature -FilePath $candidate
            $versionInfo = [Diagnostics.FileVersionInfo]::GetVersionInfo($candidate)
            if ($signature.Status -eq [Management.Automation.SignatureStatus]::Valid -and
                $null -ne $signature.SignerCertificate -and
                $versionInfo.ProductName -ceq 'Git' -and
                $versionInfo.CompanyName -ceq 'The Git Development Community') {
                $gitExecutable = [IO.Path]::GetFullPath($candidate)
                $trustedGitEvidence = (
                    "authenticode=$($signature.SignerCertificate.Thumbprint) " +
                    "version=$($versionInfo.ProductVersion)")
                break
            }
        }
        if ([string]::IsNullOrWhiteSpace($gitExecutable)) {
            throw 'Windows 工作流门禁未找到 Program Files 下签名有效的官方 Git for Windows。'
        }
    }
    else {
        $gitExecutable = '/usr/bin/git'
        if (-not (Test-Path -LiteralPath $gitExecutable -PathType Leaf)) {
            throw '非 Windows 工作流门禁要求使用系统只读路径 /usr/bin/git。'
        }
        $trustedGitEvidence = 'systemPath=/usr/bin/git'
    }

    $projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
    $headRevisionOutput = @(& $gitExecutable -C $projectRoot rev-parse --verify HEAD)
    $headRevisionExitCode = $LASTEXITCODE
    if ($headRevisionExitCode -ne 0 -or $headRevisionOutput.Count -ne 1) {
        throw "无法从工作流门禁目录解析唯一 HEAD，Git 退出码：$headRevisionExitCode。"
    }
    $headRevision = ([string]$headRevisionOutput[0]).Trim()
    if ($headRevision -cnotmatch '^[0-9a-f]{40}$' -or
        $headRevision -cne $ExpectedSourceRevision) {
        throw (
            '工作流期望源码提交与实际检出 HEAD 不一致；' +
            "期望：$ExpectedSourceRevision，实际：$headRevision。")
    }
    $env:TGF_SOURCE_REVISION = $ExpectedSourceRevision
    Write-Output (
        "[FRAMEWORK_WORKFLOW_GIT_READY] executable=$gitExecutable " +
        "sourceRevision=$ExpectedSourceRevision trust=$trustedGitEvidence")

    $ciScript = Join-Path $PSScriptRoot 'Invoke-FrameworkCI.ps1'
    if (-not (Test-Path -LiteralPath $ciScript -PathType Leaf)) {
        throw "缺少框架 CI 实现：$ciScript。"
    }

    $powerShellPath = [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
    if ([string]::IsNullOrWhiteSpace($powerShellPath) -or
        -not (Test-Path -LiteralPath $powerShellPath -PathType Leaf)) {
        throw '无法解析当前 PowerShell 进程的绝对路径。'
    }

    if ([string]::IsNullOrWhiteSpace($env:SOURCE_DATE_EPOCH)) {
        $sourceDateEpoch = @(& $gitExecutable -C $projectRoot show -s --format=%ct HEAD)
        $gitExitCode = $LASTEXITCODE
        if ($gitExitCode -ne 0 -or $sourceDateEpoch.Count -ne 1 -or
            [string]::IsNullOrWhiteSpace([string]$sourceDateEpoch[0])) {
            throw "无法从当前提交解析 SOURCE_DATE_EPOCH，Git 退出码：$gitExitCode。"
        }

        $env:SOURCE_DATE_EPOCH = ([string]$sourceDateEpoch[0]).Trim()
    }

    $ciArguments = [System.Collections.Generic.List[string]]::new()
    $ciArguments.Add('-ProfileId')
    $ciArguments.Add($ProfileId)
    $ciArguments.Add('-RequiredNodeMajor')
    $ciArguments.Add([string]$RequiredNodeMajor)
    $ciArguments.Add('-PackageVersion')
    $ciArguments.Add($PackageVersion)

    foreach ($switchName in @(
            'RunNuGetCleanRestore',
            'RunNetworkIntegration',
            'RunStage7WindowsPlayerCapture',
            'RunStage3SamePlayerDemo',
            'CleanAndroidInstall',
            'SkipArchive',
            'ArchiveExistingBuild',
            'RequireComplete',
            'RequirePlatformSmoke')) {
        if ([bool](Get-Variable -Name $switchName -ValueOnly)) {
            $ciArguments.Add("-$switchName")
        }
    }

    $gitOptionalLocksSnapshot = [Environment]::GetEnvironmentVariable(
        'GIT_OPTIONAL_LOCKS',
        [EnvironmentVariableTarget]::Process)
    $pathSnapshot = [Environment]::GetEnvironmentVariable(
        'PATH',
        [EnvironmentVariableTarget]::Process)
    $trustedGitDirectory = Split-Path -Parent $gitExecutable
    $ciPath = if ([string]::IsNullOrEmpty($pathSnapshot)) {
        $trustedGitDirectory
    }
    else {
        $trustedGitDirectory + [IO.Path]::PathSeparator + $pathSnapshot
    }
    try {
        [Environment]::SetEnvironmentVariable(
            'GIT_OPTIONAL_LOCKS',
            '0',
            [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable(
            'PATH',
            $ciPath,
            [EnvironmentVariableTarget]::Process)
        $ciOutput = @(& $powerShellPath -NoProfile -File $ciScript @ciArguments 2>&1 |
            ForEach-Object {
                $line = [string]$_
                Write-Host $line
                $line
            })
        $ciExitCode = $LASTEXITCODE
    }
    finally {
        [Environment]::SetEnvironmentVariable(
            'GIT_OPTIONAL_LOCKS',
            $gitOptionalLocksSnapshot,
            [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable(
            'PATH',
            $pathSnapshot,
            [EnvironmentVariableTarget]::Process)
    }
    $gitOptionalLocksRestored = [Environment]::GetEnvironmentVariable(
        'GIT_OPTIONAL_LOCKS',
        [EnvironmentVariableTarget]::Process)
    $pathRestored = [Environment]::GetEnvironmentVariable(
        'PATH',
        [EnvironmentVariableTarget]::Process)
    if (-not [string]::Equals(
            $gitOptionalLocksSnapshot,
            $gitOptionalLocksRestored,
            [StringComparison]::Ordinal) -or
        -not [string]::Equals(
            $pathSnapshot,
            $pathRestored,
            [StringComparison]::Ordinal)) {
        throw '框架 CI 子进程结束后 Git optional-locks 或 PATH 环境没有精确恢复。'
    }

    Assert-FrameworkWorkflowGateResult `
        -OutputLines $ciOutput `
        -ExitCode $ciExitCode `
        -ExpectedCompletion $ExpectedCompletion `
        -ProfileId $ProfileId

    Write-Output (
        "[FRAMEWORK_WORKFLOW_GATE_READY] profile=$ProfileId " +
        "completion=$ExpectedCompletion exitCode=$ciExitCode")
}

[CmdletBinding()]
param(
    [ValidatePattern('^[0-9a-f]{32}$')]
    [string]$VerificationNonce = ([Guid]::NewGuid().ToString('N'))
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$workflowGateScript = Join-Path $PSScriptRoot 'FrameworkWorkflowGate.ps1'
if (-not (Test-Path -LiteralPath $workflowGateScript -PathType Leaf)) {
    throw "缺少工作流门禁实现：$workflowGateScript。"
}
. $workflowGateScript

function Assert-Accepted {
    param(
        [Parameter(Mandatory = $true)]
        [string[]]$OutputLines,

        [Parameter(Mandatory = $true)]
        [int]$ExitCode,

        [Parameter(Mandatory = $true)]
        [ValidateSet('Complete', 'Partial')]
        [string]$ExpectedCompletion,

        [Parameter(Mandatory = $true)]
        [string]$ProfileId,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    try {
        Assert-FrameworkWorkflowGateResult `
            -OutputLines $OutputLines `
            -ExitCode $ExitCode `
            -ExpectedCompletion $ExpectedCompletion `
            -ProfileId $ProfileId
    }
    catch {
        throw "$Description 本应通过，但被拒绝：$($_.Exception.Message)"
    }
}

function Assert-Rejected {
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string[]]$OutputLines,

        [Parameter(Mandatory = $true)]
        [int]$ExitCode,

        [Parameter(Mandatory = $true)]
        [ValidateSet('Complete', 'Partial')]
        [string]$ExpectedCompletion,

        [Parameter(Mandatory = $true)]
        [string]$ProfileId,

        [Parameter(Mandatory = $true)]
        [string]$Description,

        [AllowEmptyString()]
        [string]$ExpectedErrorMessage = ''
    )

    $rejected = $false
    $actualErrorMessage = ''
    try {
        Assert-FrameworkWorkflowGateResult `
            -OutputLines $OutputLines `
            -ExitCode $ExitCode `
            -ExpectedCompletion $ExpectedCompletion `
            -ProfileId $ProfileId
    }
    catch {
        $rejected = $true
        $actualErrorMessage = $_.Exception.Message
    }

    if (-not $rejected) {
        throw "$Description 本应被拒绝，但门禁错误地接受了该结果。"
    }
    if (-not [string]::IsNullOrEmpty($ExpectedErrorMessage) -and
        $actualErrorMessage -cne $ExpectedErrorMessage) {
        throw (
            "$Description 的失败原因未保留原始子进程错误；" +
            "期望：$ExpectedErrorMessage 实际：$actualErrorMessage")
    }
}

$completeMarker = '[FRAMEWORK_CI_READY] profile=development-windows target=Windows'
$partialMarker = '[FRAMEWORK_CI_PARTIAL_READY] profile=release-android target=Android'

Assert-Accepted `
    -OutputLines @('普通日志', $completeMarker) `
    -ExitCode 0 `
    -ExpectedCompletion Complete `
    -ProfileId development-windows `
    -Description '唯一完整成功标记'
Assert-Accepted `
    -OutputLines @('普通日志', $partialMarker) `
    -ExitCode 0 `
    -ExpectedCompletion Partial `
    -ProfileId release-android `
    -Description '唯一部分成功标记'

Assert-Rejected `
    -OutputLines @('失败日志', '', $completeMarker) `
    -ExitCode 7 `
    -ExpectedCompletion Complete `
    -ProfileId development-windows `
    -Description '包含空输出行的非零退出码' `
    -ExpectedErrorMessage '框架 CI 子进程失败，退出码：7。'
Assert-Rejected -OutputLines @('普通日志') -ExitCode 0 -ExpectedCompletion Complete -ProfileId development-windows -Description '缺少完整标记'
Assert-Rejected -OutputLines @($completeMarker, $completeMarker) -ExitCode 0 -ExpectedCompletion Complete -ProfileId development-windows -Description '重复完整标记'
Assert-Rejected -OutputLines @($completeMarker, $partialMarker) -ExitCode 0 -ExpectedCompletion Complete -ProfileId development-windows -Description '完整结果混入部分标记'
Assert-Rejected -OutputLines @('[FRAMEWORK_CI_READY] profile=release-windows target=Windows') -ExitCode 0 -ExpectedCompletion Complete -ProfileId development-windows -Description '完整标记身份错误'
Assert-Rejected -OutputLines @('[FRAMEWORK_CI_READY] profile=development-windows target=Android') -ExitCode 0 -ExpectedCompletion Complete -ProfileId development-windows -Description '完整标记目标错误'
Assert-Rejected -OutputLines @('[framework_ci_ready] profile=development-windows target=Windows') -ExitCode 0 -ExpectedCompletion Complete -ProfileId development-windows -Description '完整标记大小写错误'
Assert-Rejected -OutputLines @($completeMarker) -ExitCode 0 -ExpectedCompletion complete -ProfileId development-windows -Description '完成类型大小写错误'
Assert-Rejected -OutputLines @('普通日志') -ExitCode 0 -ExpectedCompletion Partial -ProfileId release-android -Description '缺少部分标记'
Assert-Rejected -OutputLines @($partialMarker, $partialMarker) -ExitCode 0 -ExpectedCompletion Partial -ProfileId release-android -Description '重复部分标记'
Assert-Rejected -OutputLines @($partialMarker, $completeMarker) -ExitCode 0 -ExpectedCompletion Partial -ProfileId release-android -Description '部分结果混入完整标记'
Assert-Rejected -OutputLines @('[FRAMEWORK_CI_PARTIAL_READY] profile=development-android target=Android') -ExitCode 0 -ExpectedCompletion Partial -ProfileId release-android -Description '部分标记身份错误'
Assert-Rejected -OutputLines @('[framework_ci_partial_ready] profile=release-android target=Android') -ExitCode 0 -ExpectedCompletion Partial -ProfileId release-android -Description '部分标记大小写错误'
Assert-Rejected -OutputLines @("前缀$completeMarker") -ExitCode 0 -ExpectedCompletion Complete -ProfileId development-windows -Description '非行首完整标记伪装'

Write-Output "[FRAMEWORK_WORKFLOW_GATE_ASSERT_CASES_READY] nonce=$VerificationNonce cases=16"

function New-FakeFrameworkCiScript {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string[]]$OutputLines,

        [Parameter(Mandatory = $true)]
        [int]$ExitCode
    )

    $scriptLines = [Collections.Generic.List[string]]::new()
    foreach ($headerLine in @(
            '[CmdletBinding()]',
            'param(',
            '    [Parameter(Mandatory = $true)] [string]$ProfileId,',
            '    [Parameter(Mandatory = $true)] [int]$RequiredNodeMajor,',
            '    [Parameter(Mandatory = $true)] [string]$PackageVersion,',
            '    [switch]$RunNuGetCleanRestore,',
            '    [switch]$RunNetworkIntegration,',
            '    [switch]$RunStage7WindowsPlayerCapture,',
            '    [switch]$RunStage3SamePlayerDemo,',
            '    [switch]$CleanAndroidInstall,',
            '    [switch]$SkipArchive,',
            '    [switch]$ArchiveExistingBuild,',
            '    [switch]$RequireComplete,',
            '    [switch]$RequirePlatformSmoke',
            ')',
            '$fakeGitCommand = @(Get-Command -Name git -CommandType Application -ErrorAction Stop)[0]',
            'Write-Output ("[FAKE_FRAMEWORK_CI_GIT] optionalLocks=$env:GIT_OPTIONAL_LOCKS " +',
            '    "executable=$($fakeGitCommand.Source)")',
            'Write-Output (',
            '    "[FAKE_FRAMEWORK_CI_ARGS] profile=$ProfileId node=$RequiredNodeMajor package=$PackageVersion " +',
            '    "source=$env:TGF_SOURCE_REVISION " +',
            '    "RunNuGetCleanRestore=$([bool]$RunNuGetCleanRestore) " +',
            '    "RunNetworkIntegration=$([bool]$RunNetworkIntegration) " +',
            '    "RunStage7WindowsPlayerCapture=$([bool]$RunStage7WindowsPlayerCapture) " +',
            '    "RunStage3SamePlayerDemo=$([bool]$RunStage3SamePlayerDemo) " +',
            '    "CleanAndroidInstall=$([bool]$CleanAndroidInstall) " +',
            '    "SkipArchive=$([bool]$SkipArchive) " +',
            '    "ArchiveExistingBuild=$([bool]$ArchiveExistingBuild) " +',
            '    "RequireComplete=$([bool]$RequireComplete) " +',
            '    "RequirePlatformSmoke=$([bool]$RequirePlatformSmoke)")')) {
        $scriptLines.Add($headerLine)
    }
    foreach ($line in $OutputLines) {
        $escapedLine = $line.Replace("'", "''")
        $scriptLines.Add("Write-Output '$escapedLine'")
    }
    $scriptLines.Add("exit $ExitCode")
    $scriptLines | Set-Content -LiteralPath $Path -Encoding utf8NoBOM
}

function Invoke-CopiedWorkflowGateCli {
    param(
        [Parameter(Mandatory = $true)]
        [string]$EntryPath,

        [Parameter(Mandatory = $true)]
        [ValidateSet('Complete', 'Partial')]
        [string]$ExpectedCompletion,

        [Parameter(Mandatory = $true)]
        [string]$ProfileId,

        [Parameter(Mandatory = $true)]
        [ValidatePattern('^[0-9a-f]{40}$')]
        [string]$ExpectedSourceRevision,

        [string[]]$SwitchArguments = @(),

        [hashtable]$EnvironmentOverrides = @{}
    )

    $arguments = [Collections.Generic.List[string]]::new()
    $arguments.Add('-ProfileId')
    $arguments.Add($ProfileId)
    $arguments.Add('-RequiredNodeMajor')
    $arguments.Add('24')
    $arguments.Add('-PackageVersion')
    $arguments.Add('workflow-gate-contract')
    $arguments.Add('-ExpectedSourceRevision')
    $arguments.Add($ExpectedSourceRevision)
    foreach ($switchArgument in $SwitchArguments) {
        $arguments.Add($switchArgument)
    }
    $arguments.Add('-ExpectedCompletion')
    $arguments.Add($ExpectedCompletion)

    $powerShellPath = [System.Diagnostics.Process]::GetCurrentProcess().MainModule.FileName
    $startInfo = [Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $powerShellPath
    $startInfo.UseShellExecute = $false
    $startInfo.CreateNoWindow = $true
    $startInfo.RedirectStandardOutput = $true
    $startInfo.RedirectStandardError = $true
    foreach ($environmentName in $EnvironmentOverrides.Keys) {
        $startInfo.Environment[[string]$environmentName] = `
            [string]$EnvironmentOverrides[$environmentName]
    }
    foreach ($argument in @('-NoProfile', '-NonInteractive', '-File', $EntryPath) + $arguments) {
        $startInfo.ArgumentList.Add([string]$argument)
    }

    $process = [Diagnostics.Process]::Start($startInfo)
    if ($null -eq $process) {
        throw '无法启动复制后的工作流门禁 CLI。'
    }
    try {
        $standardOutputTask = $process.StandardOutput.ReadToEndAsync()
        $standardErrorTask = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit(15000)) {
            try {
                $process.Kill($true)
            }
            finally {
                [void]$process.WaitForExit(5000)
            }
            throw "复制后的工作流门禁 CLI 超时，已终止进程树：$EntryPath。"
        }
        $standardOutput = $standardOutputTask.GetAwaiter().GetResult()
        $standardError = $standardErrorTask.GetAwaiter().GetResult()
        return [PSCustomObject]@{
            output = @($standardOutput -split "`r?`n" | Where-Object {
                    -not [string]::IsNullOrWhiteSpace($_)
                })
            error = $standardError
            exitCode = $process.ExitCode
        }
    }
    finally {
        $process.Dispose()
    }
}

function Assert-CopiedCliAccepted {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Result,

        [Parameter(Mandatory = $true)]
        [string]$Description,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedForwardingLine
    )

    $gateMarkerCount = @($Result.output | Where-Object {
            [string]$_ -cmatch '^\[FRAMEWORK_WORKFLOW_GATE_READY\](?:\s|$)'
        }).Count
    $forwardingLineCount = @($Result.output | Where-Object {
            [string]$_ -ceq $ExpectedForwardingLine
        }).Count
    $gateGitLines = @($Result.output | Where-Object {
            [string]$_ -cmatch '^\[FRAMEWORK_WORKFLOW_GIT_READY\](?:\s|$)'
        })
    $childGitLines = @($Result.output | Where-Object {
            [string]$_ -cmatch '^\[FAKE_FRAMEWORK_CI_GIT\](?:\s|$)'
        })
    $gitContractMatches = $false
    if ($gateGitLines.Count -eq 1 -and $childGitLines.Count -eq 1) {
        $gateGitMatch = [Regex]::Match(
            [string]$gateGitLines[0],
            '^\[FRAMEWORK_WORKFLOW_GIT_READY\] executable=(.+) sourceRevision=[0-9a-f]{40} trust=.+$')
        $childGitMatch = [Regex]::Match(
            [string]$childGitLines[0],
            '^\[FAKE_FRAMEWORK_CI_GIT\] optionalLocks=0 executable=(.+)$')
        if ($gateGitMatch.Success -and $childGitMatch.Success) {
            $gateGitPath = [IO.Path]::GetFullPath($gateGitMatch.Groups[1].Value)
            $childGitPath = [IO.Path]::GetFullPath($childGitMatch.Groups[1].Value)
            $gitContractMatches = [string]::Equals(
                $gateGitPath,
                $childGitPath,
                [StringComparison]::OrdinalIgnoreCase)
        }
    }
    if ([int]$Result.exitCode -ne 0 -or
        $gateMarkerCount -ne 1 -or
        $forwardingLineCount -ne 1 -or
        -not $gitContractMatches) {
        throw (
            "$Description 本应通过真实 CLI 入口，但退出码、Git 子进程、参数转发或包装器标记无效：" +
            "exitCode=$($Result.exitCode) forwarding=$forwardingLineCount " +
            "gateMarkers=$gateMarkerCount gitContract=$gitContractMatches。")
    }
}

function Assert-CopiedCliRejected {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Result,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $gateMarkerCount = @($Result.output | Where-Object {
            [string]$_ -cmatch '^\[FRAMEWORK_WORKFLOW_GATE_READY\](?:\s|$)'
        }).Count
    if ([int]$Result.exitCode -eq 0 -or $gateMarkerCount -ne 0) {
        throw "$Description 本应被真实 CLI 入口拒绝，但退出码或包装器标记错误。"
    }
}

function Get-ExpectedFakeForwardingLine {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ProfileId,

        [Parameter(Mandatory = $true)]
        [ValidatePattern('^[0-9a-f]{40}$')]
        [string]$ExpectedSourceRevision,

        [string[]]$SwitchArguments = @()
    )

    $values = @(
        "[FAKE_FRAMEWORK_CI_ARGS] profile=$ProfileId node=24 package=workflow-gate-contract " +
        "source=$ExpectedSourceRevision")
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
        $values += "$switchName=$($SwitchArguments -ccontains "-$switchName")"
    }
    return $values -join ' '
}

$projectRoot = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$expectedSourceRevisionOutput = @(& git -C $projectRoot rev-parse --verify HEAD)
$expectedSourceRevisionExitCode = $LASTEXITCODE
if ($expectedSourceRevisionExitCode -ne 0 -or
    $expectedSourceRevisionOutput.Count -ne 1 -or
    ([string]$expectedSourceRevisionOutput[0]).Trim() -cnotmatch '^[0-9a-f]{40}$') {
    throw "无法解析工作流门禁动态契约使用的唯一 HEAD，Git 退出码：$expectedSourceRevisionExitCode。"
}
$expectedSourceRevision = ([string]$expectedSourceRevisionOutput[0]).Trim()

$temporaryParent = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..')).Path
$temporaryRoot = Join-Path `
    $temporaryParent `
    "tgf-framework-workflow-gate-$([Guid]::NewGuid().ToString('N'))"
$resolvedTemporaryRoot = [IO.Path]::GetFullPath($temporaryRoot)
$requiredTemporaryPrefix = [IO.Path]::GetFullPath($temporaryParent).
    TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
if (-not $resolvedTemporaryRoot.StartsWith(
        $requiredTemporaryPrefix,
        [StringComparison]::OrdinalIgnoreCase)) {
    throw "工作流门禁契约临时目录越出系统临时根：$resolvedTemporaryRoot。"
}

New-Item -ItemType Directory -Path $resolvedTemporaryRoot | Out-Null
$sourceDateEpochSnapshot = [Environment]::GetEnvironmentVariable('SOURCE_DATE_EPOCH')
try {
    $entryPath = Join-Path $resolvedTemporaryRoot 'Invoke-FrameworkWorkflowGate.ps1'
    $sharedPath = Join-Path $resolvedTemporaryRoot 'FrameworkWorkflowGate.ps1'
    $fakeCiPath = Join-Path $resolvedTemporaryRoot 'Invoke-FrameworkCI.ps1'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Invoke-FrameworkWorkflowGate.ps1') -Destination $entryPath
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'FrameworkWorkflowGate.ps1') -Destination $sharedPath
    $env:SOURCE_DATE_EPOCH = '1'

    $cliCases = @(
        [PSCustomObject]@{
            name = 'windows-development'
            output = @($completeMarker)
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @(
                '-RunNuGetCleanRestore',
                '-RunNetworkIntegration',
                '-RunStage7WindowsPlayerCapture',
                '-RunStage3SamePlayerDemo',
                '-RequireComplete',
                '-RequirePlatformSmoke')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'windows-release'
            output = @('[FRAMEWORK_CI_READY] profile=release-windows target=Windows')
            exitCode = 0
            completion = 'Complete'
            profile = 'release-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'android-development'
            output = @('[FRAMEWORK_CI_READY] profile=development-android target=Android')
            exitCode = 0
            completion = 'Complete'
            profile = 'development-android'
            switches = @('-CleanAndroidInstall', '-RequireComplete', '-RequirePlatformSmoke')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'android-release-partial'
            output = @($partialMarker)
            exitCode = 0
            completion = 'Partial'
            profile = 'release-android'
            switches = @('-SkipArchive')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'android-release-final'
            output = @('[FRAMEWORK_CI_READY] profile=release-android target=Android')
            exitCode = 0
            completion = 'Complete'
            profile = 'release-android'
            switches = @('-ArchiveExistingBuild', '-RequireComplete', '-RequirePlatformSmoke')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'webgl'
            output = @('[FRAMEWORK_CI_READY] profile=webgl-minigame target=WebGL')
            exitCode = 0
            completion = 'Complete'
            profile = 'webgl-minigame'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'ios'
            output = @('[FRAMEWORK_CI_READY] profile=release-ios target=iOS')
            exitCode = 0
            completion = 'Complete'
            profile = 'release-ios'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'nonzero'
            output = @('失败日志', '', $completeMarker)
            exitCode = 7
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        },
        [PSCustomObject]@{
            name = 'missing'
            output = @('普通日志')
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        },
        [PSCustomObject]@{
            name = 'duplicate'
            output = @($completeMarker, $completeMarker)
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        },
        [PSCustomObject]@{
            name = 'wrong-profile'
            output = @('[FRAMEWORK_CI_READY] profile=release-windows target=Windows')
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        },
        [PSCustomObject]@{
            name = 'lower-case'
            output = @('[framework_ci_ready] profile=development-windows target=Windows')
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        },
        [PSCustomObject]@{
            name = 'source-mismatch'
            output = @($completeMarker)
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        },
        [PSCustomObject]@{
            name = 'git-optional-locks-safe'
            output = @($completeMarker)
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $true
        },
        [PSCustomObject]@{
            name = 'git-optional-locks-unsafe'
            output = @($completeMarker)
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        },
        [PSCustomObject]@{
            name = 'git-environment-redirect'
            output = @($completeMarker)
            exitCode = 0
            completion = 'Complete'
            profile = 'development-windows'
            switches = @('-RequireComplete', '-RequirePlatformSmoke')
            accepted = $false
        })
    foreach ($case in $cliCases) {
        New-FakeFrameworkCiScript `
            -Path $fakeCiPath `
            -OutputLines ([string[]]$case.output) `
            -ExitCode ([int]$case.exitCode)
        $caseExpectedSourceRevision = if ($case.name -ceq 'source-mismatch') {
            '0000000000000000000000000000000000000000'
        }
        else {
            $expectedSourceRevision
        }
        $environmentOverrides = if ($case.name -ceq 'git-environment-redirect') {
            @{
                git_dir = $resolvedTemporaryRoot
                git_work_tree = $resolvedTemporaryRoot
            }
        }
        elseif ($case.name -ceq 'git-optional-locks-safe') {
            @{
                GIT_OPTIONAL_LOCKS = '0'
            }
        }
        elseif ($case.name -ceq 'git-optional-locks-unsafe') {
            @{
                GIT_OPTIONAL_LOCKS = '1'
            }
        }
        else {
            @{}
        }
        $result = Invoke-CopiedWorkflowGateCli `
            -EntryPath $entryPath `
            -ExpectedCompletion ([string]$case.completion) `
            -ProfileId ([string]$case.profile) `
            -ExpectedSourceRevision $caseExpectedSourceRevision `
            -SwitchArguments ([string[]]$case.switches) `
            -EnvironmentOverrides $environmentOverrides
        if ([bool]$case.accepted) {
            $expectedForwardingLine = Get-ExpectedFakeForwardingLine `
                -ProfileId ([string]$case.profile) `
                -ExpectedSourceRevision $expectedSourceRevision `
                -SwitchArguments ([string[]]$case.switches)
            Assert-CopiedCliAccepted `
                -Result $result `
                -Description ([string]$case.name) `
                -ExpectedForwardingLine $expectedForwardingLine
            $expectedResult = 'accepted'
        }
        else {
            Assert-CopiedCliRejected `
                -Result $result `
                -Description ([string]$case.name)
            $expectedResult = 'rejected'
        }
        Write-Output (
            "[FRAMEWORK_WORKFLOW_GATE_CLI_CASE_READY] nonce=$VerificationNonce " +
            "case=$($case.name) result=$expectedResult")
    }
}
finally {
    [Environment]::SetEnvironmentVariable('SOURCE_DATE_EPOCH', $sourceDateEpochSnapshot)
    foreach ($temporaryFile in @(Get-ChildItem -LiteralPath $resolvedTemporaryRoot -File)) {
        Remove-Item -LiteralPath $temporaryFile.FullName -Force
    }
    Remove-Item -LiteralPath $resolvedTemporaryRoot -Force
}

Write-Output "[FRAMEWORK_WORKFLOW_GATE_CONTRACT_READY] nonce=$VerificationNonce"
exit 0

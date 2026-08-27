[CmdletBinding()]
param(
    [string]$UnityCliPath = 'unity',
    [switch]$PrepareOnly
)

$ErrorActionPreference = 'Stop'

function Get-RequiredNUnitCount {
    param(
        [Parameter(Mandatory = $true)]
        [System.Xml.XmlElement]$Node,

        [Parameter(Mandatory = $true)]
        [string]$Name
    )

    $rawValue = $Node.GetAttribute($Name)
    $parsedValue = 0
    if ([string]::IsNullOrWhiteSpace($rawValue) -or
        -not [int]::TryParse(
            $rawValue,
            [System.Globalization.NumberStyles]::None,
            [System.Globalization.CultureInfo]::InvariantCulture,
            [ref]$parsedValue) -or
        $parsedValue -lt 0) {
        throw "Unity 阶段六真实联调结果缺少合法的 NUnit 计数字段：$Name='$rawValue'。"
    }
    return $parsedValue
}

function Publish-RedactedLog {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Source,

        [Parameter(Mandatory = $true)]
        [string]$Destination,

        [AllowNull()]
        [string]$SensitiveValue
    )

    if (-not (Test-Path -LiteralPath $Source -PathType Leaf)) {
        return
    }
    $content = [System.IO.File]::ReadAllText($Source)
    if (-not [string]::IsNullOrEmpty($SensitiveValue)) {
        $content = $content.Replace($SensitiveValue, '***')
    }
    [System.IO.File]::WriteAllText(
        $Destination,
        $content,
        [System.Text.UTF8Encoding]::new($false))
}

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$serverRoot = Join-Path $repositoryRoot 'Server\TGFReference'
$cacheRoot = Join-Path $PSScriptRoot '.cache\unity-integration'
$serverExecutable = Join-Path $cacheRoot 'framework-server.exe'
$smokeExecutable = Join-Path $cacheRoot 'protocol-smoke.exe'
$issuerExecutable = Join-Path $cacheRoot 'local-token-issuer.exe'
$tokenFile = Join-Path $cacheRoot 'credential.tmp'
$serverOutput = Join-Path $cacheRoot 'server.stdout.log'
$serverError = Join-Path $cacheRoot 'server.stderr.log'
$issuerOutput = Join-Path $cacheRoot 'issuer.stdout.log'
$issuerError = Join-Path $cacheRoot 'issuer.stderr.log'
$protocolSmokeOutput = Join-Path $cacheRoot 'protocol-smoke.log'
$unityLog = Join-Path $cacheRoot 'unity-stage6.log'
$unityCliLog = Join-Path $cacheRoot 'unity-cli-stage6.log'
$runId = [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfffZ') + '-' + [Guid]::NewGuid().ToString('N').Substring(0, 8)
$testResults = Join-Path $cacheRoot "stage6-playmode-results-$runId.xml"
$artifactTestRoot = Join-Path $repositoryRoot 'Artifacts\TestResults'
$ciLogRoot = Join-Path $repositoryRoot 'Logs\CI\TGF'
$publishedTestResults = Join-Path $artifactTestRoot 'stage6-tgf-unity-integration.xml'
$logEvidence = @(
    @{ Source = $serverOutput; Name = 'stage6-tgf-reference-server.stdout.log' },
    @{ Source = $serverError; Name = 'stage6-tgf-reference-server.stderr.log' },
    @{ Source = $issuerOutput; Name = 'stage6-tgf-token-issuer.stdout.log' },
    @{ Source = $issuerError; Name = 'stage6-tgf-token-issuer.stderr.log' },
    @{ Source = $protocolSmokeOutput; Name = 'stage6-tgf-protocol-smoke.log' },
    @{ Source = $unityCliLog; Name = 'stage6-tgf-unity-cli.log' },
    @{ Source = $unityLog; Name = 'stage6-tgf-unity-editor.log' }
)
$userId = 'stage6-unity-local-user'

New-Item -ItemType Directory -Path $cacheRoot -Force | Out-Null
New-Item -ItemType Directory -Path $artifactTestRoot -Force | Out-Null
New-Item -ItemType Directory -Path $ciLogRoot -Force | Out-Null
foreach ($scratchFile in @(
        $tokenFile,
        $serverOutput,
        $serverError,
        $issuerOutput,
        $issuerError,
        $protocolSmokeOutput,
        $unityLog,
        $unityCliLog)) {
    if (Test-Path -LiteralPath $scratchFile -PathType Leaf) {
        Remove-Item -LiteralPath $scratchFile -Force
    }
}
if (Test-Path -LiteralPath $publishedTestResults -PathType Leaf) {
    Remove-Item -LiteralPath $publishedTestResults -Force
}
foreach ($evidence in $logEvidence) {
    $publishedLog = Join-Path $ciLogRoot $evidence.Name
    if (Test-Path -LiteralPath $publishedLog -PathType Leaf) {
        Remove-Item -LiteralPath $publishedLog -Force
    }
}
Push-Location $repositoryRoot
try {
    & git check-ignore --quiet -- 'Tools/TGF/.cache/unity-integration'
    if ($LASTEXITCODE -ne 0) {
        throw '阶段六联调缓存目录未被 Git 忽略。'
    }
} finally {
    Pop-Location
}

& (Join-Path $PSScriptRoot 'Sync-TGFUnityProtocol.ps1') -Check | Out-Host
& (Join-Path $PSScriptRoot 'Test-TGFUnityClientStatic.ps1') | Out-Host

Push-Location $serverRoot
try {
    & go build -o $serverExecutable .
    if ($LASTEXITCODE -ne 0) {
        throw "参考服务器构建失败，退出码 $LASTEXITCODE"
    }
    & go build -o $smokeExecutable ./cmd/protocol-smoke
    if ($LASTEXITCODE -ne 0) {
        throw "协议冒烟客户端构建失败，退出码 $LASTEXITCODE"
    }
    & go build -o $issuerExecutable (Join-Path $PSScriptRoot 'LocalTokenIssuer\main.go')
    if ($LASTEXITCODE -ne 0) {
        throw "本地联调令牌签发器构建失败，退出码 $LASTEXITCODE"
    }
} finally {
    Pop-Location
}

$previousValues = [ordered]@{
    TGF_STAGE6_INTEGRATION = $env:TGF_STAGE6_INTEGRATION
    TGF_STAGE6_ENDPOINT = $env:TGF_STAGE6_ENDPOINT
    TGF_STAGE6_USER_ID = $env:TGF_STAGE6_USER_ID
    TGF_STAGE6_LOGIN_TOKEN = $env:TGF_STAGE6_LOGIN_TOKEN
    TGF_STAGE6_TOKEN_OUTPUT_FILE = $env:TGF_STAGE6_TOKEN_OUTPUT_FILE
}
$serverProcess = $null
$loginToken = $null
try {
    $serverProcess = Start-Process `
        -FilePath $serverExecutable `
        -WorkingDirectory $serverRoot `
        -PassThru `
        -WindowStyle Hidden `
        -RedirectStandardOutput $serverOutput `
        -RedirectStandardError $serverError

    $ready = $false
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($serverProcess.HasExited) {
            throw "参考服务器在端口就绪前退出，退出码 $($serverProcess.ExitCode)。日志位于已忽略联调缓存目录。"
        }
        $probe = [System.Net.Sockets.TcpClient]::new()
        try {
            $connectTask = $probe.ConnectAsync('127.0.0.1', 8082)
            if ($connectTask.Wait(250) -and $probe.Connected) {
                $ready = $true
                break
            }
        } catch {
            # 端口尚未就绪时继续有界重试。
        } finally {
            $probe.Dispose()
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $ready) {
        throw '参考服务器 WebSocket 端口在 15 秒内未就绪。'
    }

    Push-Location $serverRoot
    try {
        & $smokeExecutable 2>&1 | Tee-Object -FilePath $protocolSmokeOutput | Out-Host
        $protocolSmokeExitCode = $LASTEXITCODE
        if ($protocolSmokeExitCode -ne 0) {
            throw "服务端协议冒烟失败，退出码 $protocolSmokeExitCode"
        }
    } finally {
        Pop-Location
    }

    $env:TGF_STAGE6_USER_ID = $userId
    $env:TGF_STAGE6_TOKEN_OUTPUT_FILE = $tokenFile
    $issuer = Start-Process `
        -FilePath $issuerExecutable `
        -WorkingDirectory $serverRoot `
        -PassThru `
        -Wait `
        -WindowStyle Hidden `
        -RedirectStandardOutput $issuerOutput `
        -RedirectStandardError $issuerError
    if ($issuer.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $tokenFile -PathType Leaf)) {
        throw '本地联调短期凭据签发失败；敏感输出不会显示。'
    }

    $loginToken = [System.IO.File]::ReadAllText($tokenFile)
    if ([string]::IsNullOrWhiteSpace($loginToken) -or $loginToken.Length -gt 4096) {
        throw '本地联调短期凭据长度异常。'
    }
    $env:TGF_STAGE6_LOGIN_TOKEN = $loginToken
    $env:TGF_STAGE6_ENDPOINT = 'ws://127.0.0.1:8082/ws'

    if ($PrepareOnly) {
        Write-Output '[TGF_UNITY_INTEGRATION_PREPARED] 参考服、协议冒烟和进程环境凭据边界已验证；未启动 Unity。'
        return
    }

    $unityCommand = Get-Command -Name $UnityCliPath -ErrorAction Stop | Select-Object -First 1
    if ($unityCommand.CommandType -ne [System.Management.Automation.CommandTypes]::Application) {
        throw "Unity CLI 必须解析为本机可执行文件：$UnityCliPath"
    }
    $resolvedUnityCli = $unityCommand.Path
    $unityCliVersion = (& $resolvedUnityCli --version 2>&1 | Out-String).Trim()
    $unityCliVersionExitCode = $LASTEXITCODE
    if ($unityCliVersionExitCode -ne 0 -or [string]::IsNullOrWhiteSpace($unityCliVersion)) {
        throw "Unity CLI 版本检查失败，退出码 $unityCliVersionExitCode。"
    }
    Write-Output "[TGF_UNITY_CLI_READY] path=$resolvedUnityCli version=$unityCliVersion"

    $env:TGF_STAGE6_INTEGRATION = '1'
    $testStartedUtc = [DateTime]::UtcNow
    [System.IO.File]::WriteAllText(
        $unityCliLog,
        "[TGF_UNITY_CLI_INVOCATION] path=$resolvedUnityCli version=$unityCliVersion startedUtc=$($testStartedUtc.ToString('o'))$([Environment]::NewLine)",
        [System.Text.UTF8Encoding]::new($false))
    & $resolvedUnityCli test $repositoryRoot `
        --mode PlayMode `
        --filter 'TGF.Game.Tests.PlayMode.Stage6.Stage6TgfIntegrationTests' `
        --output $testResults `
        --report-format nunit `
        --non-interactive `
        -- `
        -nographics `
        -logFile $unityLog `
        2>&1 | Tee-Object -FilePath $unityCliLog -Append | Out-Host
    $unityExitCode = $LASTEXITCODE
    [System.IO.File]::AppendAllText(
        $unityCliLog,
        "[TGF_UNITY_CLI_EXIT] code=$unityExitCode endedUtc=$([DateTime]::UtcNow.ToString('o'))$([Environment]::NewLine)",
        [System.Text.UTF8Encoding]::new($false))
    if ($unityExitCode -ne 0) {
        throw "Unity 阶段六真实联调失败，退出码 $unityExitCode；日志将发布到 Logs/CI/TGF。"
    }
    if (-not (Test-Path -LiteralPath $testResults -PathType Leaf)) {
        throw 'Unity 阶段六真实联调未生成测试结果。'
    }
    if ([System.IO.File]::GetLastWriteTimeUtc($testResults) -lt $testStartedUtc.AddSeconds(-2)) {
        throw 'Unity 阶段六真实联调测试结果不是本轮生成的新鲜证据。'
    }

    [xml]$results = Get-Content -LiteralPath $testResults -Raw
    [System.Xml.XmlElement]$testRun = $results.'test-run'
    if ($null -eq $testRun) {
        throw 'Unity 阶段六真实联调结果缺少 NUnit test-run 根节点。'
    }
    $total = Get-RequiredNUnitCount -Node $testRun -Name 'total'
    $passed = Get-RequiredNUnitCount -Node $testRun -Name 'passed'
    $failed = Get-RequiredNUnitCount -Node $testRun -Name 'failed'
    $skipped = Get-RequiredNUnitCount -Node $testRun -Name 'skipped'
    $inconclusive = Get-RequiredNUnitCount -Node $testRun -Name 'inconclusive'
    $testCaseCount = Get-RequiredNUnitCount -Node $testRun -Name 'testcasecount'

    if ($total -le 0 -or
        $testCaseCount -ne $total -or
        ($passed + $failed + $skipped + $inconclusive) -ne $total -or
        $passed -ne $total -or
        $failed -ne 0 -or
        $skipped -ne 0 -or
        $inconclusive -ne 0 -or
        $testRun.GetAttribute('result') -ne 'Passed') {
        throw "Unity 阶段六真实联调结果未满足全量通过：total=$total passed=$passed failed=$failed skipped=$skipped inconclusive=$inconclusive testcasecount=$testCaseCount result=$($testRun.GetAttribute('result'))。"
    }

    $xmlStartTime = [DateTimeOffset]::MinValue
    if (-not [DateTimeOffset]::TryParse(
            $testRun.GetAttribute('start-time'),
            [System.Globalization.CultureInfo]::InvariantCulture,
            [System.Globalization.DateTimeStyles]::AssumeUniversal -bor [System.Globalization.DateTimeStyles]::AdjustToUniversal,
            [ref]$xmlStartTime) -or
        $xmlStartTime.UtcDateTime -lt $testStartedUtc.AddSeconds(-5)) {
        throw "Unity 阶段六真实联调 XML 的 start-time 不是本轮运行时间：$($testRun.GetAttribute('start-time'))。"
    }

    $testCases = @($results.SelectNodes('//test-case'))
    if ($testCases.Count -ne $total -or @($testCases | Where-Object { $_.result -ne 'Passed' }).Count -ne 0) {
        throw 'Unity 阶段六真实联调 XML 的测试用例明细与汇总不一致。'
    }
    $fixtureName = 'TGF.Game.Tests.PlayMode.Stage6.Stage6TgfIntegrationTests'
    if (@($testCases | Where-Object { $_.classname -ne $fixtureName }).Count -ne 0) {
        throw 'Unity 阶段六真实联调筛选器执行了目标测试夹具以外的用例。'
    }
    $realIntegrationCases = @($testCases | Where-Object {
        $_.classname -eq $fixtureName -and
        $_.methodname -eq '真实参考服应完成握手鉴权心跳回显和推送'
    })
    if ($realIntegrationCases.Count -ne 1 -or $realIntegrationCases[0].result -ne 'Passed') {
        throw 'Unity 阶段六真实参考服用例未被唯一执行并通过。'
    }

    Copy-Item -LiteralPath $testResults -Destination $publishedTestResults -Force
    Write-Output '[TGF_UNITY_INTEGRATION_READY] 握手、鉴权、心跳、Echo、RequestPush 和 Push 已通过。'
} finally {
    if ($serverProcess -and -not $serverProcess.HasExited) {
        Stop-Process -Id $serverProcess.Id -Force
        $serverProcess.WaitForExit()
    }

    $resolvedTokenFile = [System.IO.Path]::GetFullPath($tokenFile)
    $resolvedCacheRoot = [System.IO.Path]::GetFullPath($cacheRoot).TrimEnd('\') + '\'
    if ($resolvedTokenFile.StartsWith($resolvedCacheRoot, [StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $resolvedTokenFile -PathType Leaf)) {
        Remove-Item -LiteralPath $resolvedTokenFile -Force
    }

    foreach ($evidence in $logEvidence) {
        Publish-RedactedLog `
            -Source $evidence.Source `
            -Destination (Join-Path $ciLogRoot $evidence.Name) `
            -SensitiveValue $loginToken
    }
    if ((Test-Path -LiteralPath $testResults -PathType Leaf) -and
        -not (Test-Path -LiteralPath $publishedTestResults -PathType Leaf)) {
        Copy-Item -LiteralPath $testResults -Destination $publishedTestResults -Force
    }

    foreach ($entry in $previousValues.GetEnumerator()) {
        if ($null -eq $entry.Value) {
            Remove-Item "Env:$($entry.Key)" -ErrorAction SilentlyContinue
        } else {
            [Environment]::SetEnvironmentVariable($entry.Key, [string]$entry.Value, [EnvironmentVariableTarget]::Process)
        }
    }
    $loginToken = $null
}

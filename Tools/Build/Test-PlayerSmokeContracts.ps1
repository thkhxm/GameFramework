[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [string]$NodePath = 'node',

    [ValidateRange(0, 99)]
    [int]$RequiredNodeMajor = 0
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Get-SmokeContractFunctionSource {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ScriptPath
    )

    $tokens = $null
    $errors = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseFile(
        $ScriptPath,
        [ref]$tokens,
        [ref]$errors)
    if ($errors.Count -gt 0) {
        $details = @($errors | ForEach-Object {
                "$($_.Extent.StartLineNumber):$($_.Extent.StartColumnNumber) $($_.Message)"
            }) -join '; '
        throw "Player 冒烟脚本语法解析失败：$ScriptPath。$details"
    }

    $requiredNames = @('Assert-SmokeIdentitySequence')
    if ($ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -eq 'Assert-NoTgfStructuredFailure'
            }, $true)) {
        $requiredNames += 'Assert-NoTgfStructuredFailure'
    }
    if ($ast.Find({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $node.Name -eq 'Get-AndroidPackageProcessIds'
            }, $true)) {
        $requiredNames += 'Get-AndroidPackageProcessIds'
    }

    $definitions = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst]
            }, $true) | Where-Object {
                $requiredNames -contains $_.Name
            })
    foreach ($requiredName in $requiredNames) {
        if (@($definitions | Where-Object Name -eq $requiredName).Count -ne 1) {
            throw "Player 冒烟脚本必须包含唯一函数 $requiredName：$ScriptPath。"
        }
    }

    function Test-IsDirectScriptCommand {
        param(
            [Parameter(Mandatory = $true)]
            [System.Management.Automation.Language.CommandAst]$Command
        )

        $ancestor = $Command.Parent
        while ($null -ne $ancestor) {
            if ($ancestor -is [System.Management.Automation.Language.FunctionDefinitionAst] -or
                $ancestor -is [System.Management.Automation.Language.ScriptBlockExpressionAst]) {
                return $false
            }

            $ancestor = $ancestor.Parent
        }

        return $true
    }

    $allCommands = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst]
            }, $true))
    $validationCalls = @($allCommands | Where-Object {
            $_.GetCommandName() -eq 'Assert-SmokeIdentitySequence'
        })
    $scriptName = [IO.Path]::GetFileName($ScriptPath)
    if ($scriptName -eq 'Invoke-iOSPlayerSmoke.ps1') {
        $ownedValidationCalls = @($validationCalls | Where-Object {
                $ancestor = $_.Parent
                while ($null -ne $ancestor -and
                    $ancestor -isnot [System.Management.Automation.Language.FunctionDefinitionAst]) {
                    if ($ancestor -is [System.Management.Automation.Language.ScriptBlockExpressionAst]) {
                        break
                    }

                    $ancestor = $ancestor.Parent
                }

                $ancestor -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                $ancestor.Name -eq 'Invoke-DeviceLaunch'
            })
        $entryCalls = @($allCommands | Where-Object {
                $_.GetCommandName() -eq 'Invoke-DeviceLaunch' -and
                (Test-IsDirectScriptCommand -Command $_)
            })
        if ($ownedValidationCalls.Count -ne 2 -or $entryCalls.Count -ne 1) {
            throw "iOS 冒烟必须由脚本入口唯一调用含两次终态断言的 Invoke-DeviceLaunch：$ScriptPath。"
        }
    }
    else {
        $expectedDirectCallCount = switch ($scriptName) {
            'Invoke-WindowsPlayerSmoke.ps1' { 1 }
            'Invoke-AndroidPlayerSmoke.ps1' { 2 }
            'Invoke-WebGLPlayerSmoke.ps1' { 1 }
            default { throw "未知 Player 冒烟脚本：$ScriptPath。" }
        }
        $directValidationCalls = @($validationCalls | Where-Object {
                Test-IsDirectScriptCommand -Command $_
            })
        if ($directValidationCalls.Count -ne $expectedDirectCallCount) {
            throw "Player 冒烟脚本入口的终态断言调用数不正确：$ScriptPath，期望 $expectedDirectCallCount，实际 $($directValidationCalls.Count)。"
        }
    }

    return ($definitions | ForEach-Object { $_.Extent.Text }) -join [Environment]::NewLine
}

function Assert-PowerShellSmokeContract {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Name,

        [Parameter(Mandatory = $true)]
        [string]$ScriptPath,

        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$ConsolePrefix
    )

    $functionSource = Get-SmokeContractFunctionSource -ScriptPath $ScriptPath
    & {
        param($ImportedFunctions, $PlatformName, $Prefix)

        Invoke-Expression $ImportedFunctions
        $manifest = [pscustomobject]@{
            profileId = 'contract-profile'
            target = 'ContractTarget'
            buildNumber = 'contract-build'
            sourceRevision = '0123456789abcdef0123456789abcdef01234567'
            manifestSha256 = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'
        }
        $identity =
            "${Prefix}[TGF] severity=Information profileId=`"$($manifest.profileId)`" target=`"$($manifest.target)`" buildNumber=`"$($manifest.buildNumber)`" sourceRevision=`"$($manifest.sourceRevision)`" manifestSha256=`"$($manifest.manifestSha256)`""
        $aot = "${Prefix}[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]"
        $dotweenAot = "${Prefix}[FRAMEWORK_DOTWEEN_AOT_READY]"
        $full = "${Prefix}[FRAMEWORK_SMOKE_FULL_READY]"
        $shutdown = "${Prefix}[FRAMEWORK_SMOKE_SHUTDOWN_READY]"
        $positive = @($identity, $aot, $full, $shutdown) -join [Environment]::NewLine

        Assert-SmokeIdentitySequence `
            -LogText $positive `
            -Manifest $manifest `
            -LogPath "$PlatformName-positive.log"

        if ($PlatformName -eq 'Windows') {
            $dotweenPositive =
                @($identity, $dotweenAot, $aot, $full, $shutdown) -join [Environment]::NewLine
            Assert-SmokeIdentitySequence `
                -LogText $dotweenPositive `
                -Manifest $manifest `
                -LogPath 'windows-dotween-positive.log' `
                -RequireDotween $true
        }

        function Assert-Rejected {
            param(
                [Parameter(Mandatory = $true)]
                [scriptblock]$Action,

                [Parameter(Mandatory = $true)]
                [string]$CaseName
            )

            $rejected = $false
            try {
                & $Action
            }
            catch {
                $rejected = $true
            }

            if (-not $rejected) {
                throw "$PlatformName 冒烟契约未拒绝负例：$CaseName。"
            }
        }

        Assert-Rejected -CaseName '缺少安全关闭标记' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($identity, $aot, $full) -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'missing-shutdown.log'
        }
        Assert-Rejected -CaseName '缺少 MessagePack AOT 标记' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($identity, $full, $shutdown) -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'missing-aot.log'
        }
        Assert-Rejected -CaseName '缺少完整就绪标记' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($identity, $aot, $shutdown) -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'missing-full.log'
        }
        Assert-Rejected -CaseName '完整就绪与 AOT 顺序颠倒' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($identity, $full, $aot, $shutdown) -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'reversed.log'
        }
        Assert-Rejected -CaseName '构建身份与 AOT 顺序颠倒' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($aot, $identity, $full, $shutdown) -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'identity-aot-reversed.log'
        }
        Assert-Rejected -CaseName '完整就绪与安全关闭顺序颠倒' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($identity, $aot, $shutdown, $full) -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'full-shutdown-reversed.log'
        }
        foreach ($mismatch in @(
                @{ Name = 'profileId'; Value = 'different-profile' },
                @{ Name = 'target'; Value = 'DifferentTarget' },
                @{ Name = 'buildNumber'; Value = 'different-build' },
                @{ Name = 'sourceRevision'; Value = 'ffffffffffffffffffffffffffffffffffffffff' },
                @{ Name = 'manifestSha256'; Value = 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb' }
            )) {
            $mismatchedManifest = [pscustomobject]@{
                profileId = $manifest.profileId
                target = $manifest.target
                buildNumber = $manifest.buildNumber
                sourceRevision = $manifest.sourceRevision
                manifestSha256 = $manifest.manifestSha256
            }
            $mismatchedManifest.($mismatch.Name) = $mismatch.Value
            Assert-Rejected -CaseName "构建身份字段 $($mismatch.Name) 不匹配" -Action {
                Assert-SmokeIdentitySequence `
                    -LogText $positive `
                    -Manifest $mismatchedManifest `
                    -LogPath "identity-$($mismatch.Name)-mismatch.log"
            }
        }
        foreach ($duplicateMarker in @($aot, $full, $shutdown)) {
            Assert-Rejected -CaseName "就绪标记重复：$duplicateMarker" -Action {
                Assert-SmokeIdentitySequence `
                    -LogText (@($positive, $duplicateMarker) -join [Environment]::NewLine) `
                    -Manifest $manifest `
                    -LogPath 'duplicate.log'
            }
        }
        if ($PlatformName -eq 'Windows') {
            Assert-Rejected -CaseName '缺少 DOTween AOT 标记' -Action {
                Assert-SmokeIdentitySequence `
                    -LogText $positive `
                    -Manifest $manifest `
                    -LogPath 'windows-dotween-missing.log' `
                    -RequireDotween $true
            }
            Assert-Rejected -CaseName 'DOTween AOT 标记早于构建身份' -Action {
                Assert-SmokeIdentitySequence `
                    -LogText (@($dotweenAot, $identity, $aot, $full, $shutdown) -join [Environment]::NewLine) `
                    -Manifest $manifest `
                    -LogPath 'windows-dotween-before-identity.log' `
                    -RequireDotween $true
            }
            Assert-Rejected -CaseName 'DOTween AOT 标记晚于完整就绪' -Action {
                Assert-SmokeIdentitySequence `
                    -LogText (@($identity, $aot, $full, $dotweenAot, $shutdown) -join [Environment]::NewLine) `
                    -Manifest $manifest `
                    -LogPath 'windows-dotween-after-full.log' `
                    -RequireDotween $true
            }
            Assert-Rejected -CaseName 'DOTween AOT 标记重复' -Action {
                Assert-SmokeIdentitySequence `
                    -LogText (@($identity, $dotweenAot, $aot, $full, $shutdown, $dotweenAot) -join [Environment]::NewLine) `
                    -Manifest $manifest `
                    -LogPath 'windows-dotween-duplicate.log' `
                    -RequireDotween $true
            }
        }
        Assert-Rejected -CaseName '明确失败标记' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($positive, "${Prefix}[FRAMEWORK_SMOKE_FAILED]") -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'failed.log'
        }
        Assert-Rejected -CaseName '关闭后的启动失败标记' -Action {
            Assert-SmokeIdentitySequence `
                -LogText (@($positive, "${Prefix}[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]") -join [Environment]::NewLine) `
                -Manifest $manifest `
                -LogPath 'late-bootstrap-failed.log'
        }
        foreach ($severity in @('Error', 'Fatal', 'Critical')) {
            Assert-Rejected -CaseName "结构化严重错误：$severity" -Action {
                Assert-SmokeIdentitySequence `
                    -LogText (@($positive, "${Prefix}[TGF] severity=$severity category=`"Bootstrap`"") -join [Environment]::NewLine) `
                    -Manifest $manifest `
                    -LogPath "structured-$severity.log"
            }
        }

        $ordinaryText = @(
            $positive,
            '说明：prefix [TGF] severity=Fatal 只是文档示例。') -join [Environment]::NewLine
        Assert-SmokeIdentitySequence `
            -LogText $ordinaryText `
            -Manifest $manifest `
            -LogPath "$PlatformName-ordinary.log"

        if ($PlatformName -eq 'Android') {
            $runningPids = @(Get-AndroidPackageProcessIds `
                    -Device 'contract-device' `
                    -ApplicationId 'com.tgf.contract' `
                    -CommandRunner {
                        param([string[]]$Arguments)
                        [pscustomobject]@{
                            ExitCode = 0
                            OutputLines = @('123 456')
                        }
                    })
            if ($runningPids.Count -ne 2 -or
                $runningPids[0] -ne '123' -or
                $runningPids[1] -ne '456') {
                throw 'Android PID 查询契约没有保留唯一的数字进程标识。'
            }

            $noProcessPids = @(Get-AndroidPackageProcessIds `
                    -Device 'contract-device' `
                    -ApplicationId 'com.tgf.contract' `
                    -CommandRunner {
                        param([string[]]$Arguments)
                        if ($Arguments[-1] -eq 'get-state') {
                            return [pscustomobject]@{
                                ExitCode = 0
                                OutputLines = @('device')
                            }
                        }

                        [pscustomobject]@{
                            ExitCode = 1
                            OutputLines = @()
                        }
                    })
            if ($noProcessPids.Count -ne 0) {
                throw 'Android PID 查询契约没有把在线设备上的空 pidof 结果识别为进程已退出。'
            }

            Assert-Rejected -CaseName '设备断连被误判为进程退出' -Action {
                Get-AndroidPackageProcessIds `
                    -Device 'contract-device' `
                    -ApplicationId 'com.tgf.contract' `
                    -CommandRunner {
                        param([string[]]$Arguments)
                        [pscustomobject]@{
                            ExitCode = 1
                            OutputLines = @("device 'contract-device' not found")
                        }
                    }
            }
            Assert-Rejected -CaseName '在线设备返回 pidof 异常内容' -Action {
                Get-AndroidPackageProcessIds `
                    -Device 'contract-device' `
                    -ApplicationId 'com.tgf.contract' `
                    -CommandRunner {
                        param([string[]]$Arguments)
                        if ($Arguments[-1] -eq 'get-state') {
                            return [pscustomobject]@{
                                ExitCode = 0
                                OutputLines = @('device')
                            }
                        }

                        [pscustomobject]@{
                            ExitCode = 127
                            OutputLines = @('pidof: not found')
                        }
                    }
            }
            Assert-Rejected -CaseName 'pidof 成功但没有 PID' -Action {
                Get-AndroidPackageProcessIds `
                    -Device 'contract-device' `
                    -ApplicationId 'com.tgf.contract' `
                    -CommandRunner {
                        param([string[]]$Arguments)
                        [pscustomobject]@{
                            ExitCode = 0
                            OutputLines = @()
                        }
                    }
            }
        }
    } $functionSource $Name $ConsolePrefix
}

$resolvedProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path
$contracts = @(
    [pscustomobject]@{
        Name = 'Windows'
        Path = 'Tools/Build/Invoke-WindowsPlayerSmoke.ps1'
        Prefix = ''
    },
    [pscustomobject]@{
        Name = 'Android'
        Path = 'Tools/Build/Invoke-AndroidPlayerSmoke.ps1'
        Prefix = '08-28 12:34:56.123  123  456 I Unity   : '
    },
    [pscustomobject]@{
        Name = 'iOS'
        Path = 'Tools/Build/Invoke-iOSPlayerSmoke.ps1'
        Prefix = '2026-08-28 12:34:56.123456+0800 TGFFramework[123:456] '
    },
    [pscustomobject]@{
        Name = 'WebGL'
        Path = 'Tools/Build/Invoke-WebGLPlayerSmoke.ps1'
        Prefix = '[浏览器控制台:log] '
    })

foreach ($contract in $contracts) {
    $scriptPath = Join-Path $resolvedProjectPath $contract.Path
    Assert-PowerShellSmokeContract `
        -Name $contract.Name `
        -ScriptPath $scriptPath `
        -ConsolePrefix $contract.Prefix
}

$nodeCommand = Get-Command -Name $NodePath -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($null -eq $nodeCommand) {
    throw "[FRAMEWORK_PLAYER_SMOKE_CONTRACTS_BLOCKED] 缺少 Node.js，无法执行 WebGL 动态契约：$NodePath。"
}

$nodeVersionOutput = @(& $nodeCommand.Source '--version' 2>&1 |
    ForEach-Object { $_.ToString().Trim() })
$nodeVersionExitCode = $LASTEXITCODE
$nodeVersionMatch = [regex]::Match(
    $nodeVersionOutput -join [Environment]::NewLine,
    '^v(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)$')
$actualNodeMajor = if ($nodeVersionMatch.Success) {
    [int]$nodeVersionMatch.Groups['major'].Value
}
else {
    -1
}
if ($nodeVersionExitCode -ne 0 -or
    -not $nodeVersionMatch.Success -or
    $actualNodeMajor -lt 20) {
    throw "[FRAMEWORK_PLAYER_SMOKE_CONTRACTS_BLOCKED] Node.js 必须为 20 或更高版本。输出：$($nodeVersionOutput -join [Environment]::NewLine)"
}
if ($RequiredNodeMajor -gt 0 -and $actualNodeMajor -ne $RequiredNodeMajor) {
    throw "[FRAMEWORK_PLAYER_SMOKE_CONTRACTS_BLOCKED] 当前门禁要求 Node.js 主版本精确为 $RequiredNodeMajor，实际为 $actualNodeMajor。"
}

$webGlRunnerPath = Join-Path $resolvedProjectPath 'Tools/Build/Run-WebGLSmoke.cjs'
& $nodeCommand.Source '--check' $webGlRunnerPath
if ($LASTEXITCODE -ne 0) {
    throw 'WebGL 冒烟运行器未通过 node --check。'
}

$mainDispatchOutput = @(& $nodeCommand.Source `
        $webGlRunnerPath `
        '--contract-main-dispatch' 2>&1 |
        ForEach-Object { $_.ToString() })
$mainDispatchExitCode = $LASTEXITCODE
$mainDispatchMarkerCount = @($mainDispatchOutput | Where-Object {
        $_ -eq '[FRAMEWORK_WEBGL_MAIN_DISPATCH_READY]'
    }).Count
if ($mainDispatchExitCode -ne 0 -or $mainDispatchMarkerCount -ne 1) {
    throw "WebGL 冒烟主模块没有唯一执行 run 调度与稳定窗终态契约。退出码：$mainDispatchExitCode。输出：$($mainDispatchOutput -join [Environment]::NewLine)"
}

$nodeContract = @'
const contract = require(process.argv[1]);
(async () => {
  const args = {
    'profile-id': 'contract-profile',
    target: 'ContractTarget',
    'build-number': 'contract-build',
    'source-revision': '0123456789abcdef0123456789abcdef01234567',
    'manifest-sha256': 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa',
  };
  const positive = [
    '[TGF] severity=Information profileId="contract-profile" target="ContractTarget" buildNumber="contract-build" sourceRevision="0123456789abcdef0123456789abcdef01234567" manifestSha256="aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa"',
    '[FRAMEWORK_IL2CPP_MESSAGEPACK_AOT_READY]',
    '[FRAMEWORK_SMOKE_FULL_READY]',
    '[FRAMEWORK_SMOKE_SHUTDOWN_READY]',
  ];
  const reject = (name, action) => {
    let rejected = false;
    try {
      action();
    } catch (_) {
      rejected = true;
    }
    if (!rejected) {
      throw new Error(`WebGL Node 契约未拒绝负例：${name}。`);
    }
  };

  contract.assertSmokeIdentitySequence(positive, args);
  for (const [field, value] of Object.entries({
    'profile-id': 'different-profile',
    target: 'DifferentTarget',
    'build-number': 'different-build',
    'source-revision': 'ffffffffffffffffffffffffffffffffffffffff',
    'manifest-sha256': 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb',
  })) {
    reject(`构建身份字段 ${field} 不匹配`, () =>
      contract.assertSmokeIdentitySequence(positive, { ...args, [field]: value }));
  }
  reject('缺少 MessagePack AOT 标记', () =>
    contract.assertSmokeIdentitySequence([positive[0], positive[2], positive[3]], args));
  reject('缺少完整就绪标记', () =>
    contract.assertSmokeIdentitySequence([positive[0], positive[1], positive[3]], args));
  reject('缺少安全关闭标记', () =>
    contract.assertSmokeIdentitySequence(positive.slice(0, 3), args));
  reject('构建身份与 AOT 顺序颠倒', () =>
    contract.assertSmokeIdentitySequence(
      [positive[1], positive[0], positive[2], positive[3]],
      args,
    ));
  reject('完整就绪与 AOT 顺序颠倒', () =>
    contract.assertSmokeIdentitySequence(
      [positive[0], positive[2], positive[1], positive[3]],
      args,
    ));
  reject('完整就绪与安全关闭顺序颠倒', () =>
    contract.assertSmokeIdentitySequence(
      [positive[0], positive[1], positive[3], positive[2]],
      args,
    ));
  for (const marker of positive.slice(1)) {
    reject(`就绪标记重复：${marker}`, () =>
      contract.assertSmokeIdentitySequence([...positive, marker], args));
  }
  reject('明确失败标记', () =>
    contract.assertSmokeIdentitySequence([...positive, '[FRAMEWORK_SMOKE_FAILED]'], args));
  for (const severity of ['Error', 'Fatal', 'Critical']) {
    reject(`结构化严重错误：${severity}`, () =>
      contract.assertSmokeIdentitySequence(
        [...positive, `[TGF] severity=${severity}`],
        args,
      ));
  }
  reject('页面错误终态', () =>
    contract.assertTerminalBrowserState(positive, args, [new Error('模拟页面错误')]));
  reject('浏览器断连终态', () =>
    contract.assertTerminalBrowserState(positive, args, [], false));
  reject('关闭后的启动失败标记', () =>
    contract.assertTerminalBrowserState(
      [...positive, '[FRAMEWORK_BOOTSTRAP_STARTUP_FAILED]'],
      args,
      [],
    ));
  contract.assertTerminalBrowserState(positive, args, []);

  const stableWindowStartedAt = Date.now();
  await contract.assertStableTerminalBrowserState(
    positive,
    args,
    [],
    { isConnected: () => true },
  );
  const stableWindowElapsed = Date.now() - stableWindowStartedAt;
  if (stableWindowElapsed < 900) {
    throw new Error(`WebGL 默认终态稳定窗不足一秒：${stableWindowElapsed}ms。`);
  }

  const pageHandlers = new Map();
  const browserHandlers = new Map();
  const productionOutput = [];
  const productionErrors = [];
  let connected = true;
  const fakePage = {
    on(name, handler) {
      pageHandlers.set(name, handler);
    },
    async goto() {
      for (const line of positive) {
        const handler = pageHandlers.get('console');
        handler({ text: () => line, type: () => 'log' });
      }
      return { ok: () => true, status: () => 200 };
    },
    async waitForSelector() {},
  };
  const fakeBrowser = {
    on(name, handler) {
      browserHandlers.set(name, handler);
    },
    async newPage() {
      return fakePage;
    },
    isConnected() {
      return connected;
    },
    async close() {
      connected = false;
      const handler = browserHandlers.get('disconnected');
      if (handler) {
        handler();
      }
    },
  };
  await contract.run({
    arguments: [
      '--url', 'http://127.0.0.1:65535/contract',
      '--timeout-ms', '10000',
      '--profile-id', args['profile-id'],
      '--target', args.target,
      '--build-number', args['build-number'],
      '--source-revision', args['source-revision'],
      '--manifest-sha256', args['manifest-sha256'],
    ],
    playwrightLoader: () => ({
      playwright: {
        chromium: {
          launch: async () => fakeBrowser,
        },
      },
      packageName: 'contract-playwright',
      packageVersion: '1.0.0-contract',
    }),
    stableDelayMilliseconds: 1,
    writeLog: (line) => productionOutput.push(String(line)),
    writeError: (line) => productionErrors.push(String(line)),
  });
  if (productionErrors.length !== 0) {
    throw new Error(`WebGL 可注入生产路径记录了错误：${productionErrors.join(' | ')}`);
  }
  if (
    productionOutput.filter((line) => line === '[FRAMEWORK_WEBGL_PLAYER_SMOKE_READY]').length !== 1 ||
    productionOutput.filter((line) => line.startsWith('[FRAMEWORK_PLAYWRIGHT_VERSION]')).length !== 1
  ) {
    throw new Error(`WebGL 可注入生产路径缺少唯一成功标记：${productionOutput.join(' | ')}`);
  }

  console.log('[FRAMEWORK_WEBGL_NODE_CONTRACT_READY]');
})().catch((error) => {
  console.error(error && error.stack ? error.stack : error);
  process.exitCode = 1;
});
'@
$nodeOutput = @(& $nodeCommand.Source '-e' $nodeContract $webGlRunnerPath 2>&1 |
    ForEach-Object { $_.ToString() })
$nodeExitCode = $LASTEXITCODE
if ($nodeExitCode -ne 0 -or
    $nodeOutput -notcontains '[FRAMEWORK_WEBGL_NODE_CONTRACT_READY]') {
    throw "WebGL Node 动态冒烟契约失败，退出码：$nodeExitCode。输出：$($nodeOutput -join [Environment]::NewLine)"
}

Write-Output '[FRAMEWORK_PLAYER_SMOKE_CONTRACTS_READY] platforms=Windows,Android,iOS,WebGL'

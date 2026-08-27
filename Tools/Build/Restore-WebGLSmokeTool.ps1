[CmdletBinding()]
param(
    [string]$NodePath = 'node',

    [string]$NpmPath = 'npm'
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$nodeCommand = Get-Command -Name $NodePath -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
$npmCommand = Get-Command -Name $NpmPath -CommandType Application -ErrorAction SilentlyContinue |
    Select-Object -First 1
if ($null -eq $nodeCommand -or $null -eq $npmCommand) {
    throw '[FRAMEWORK_WEBGL_SMOKE_TOOL_BLOCKED] 需要 Node.js 与 npm 才能恢复锁定的 Playwright。'
}

$nodeMajor = [int]((& $nodeCommand.Source --version).Trim().TrimStart('v').Split('.')[0])
if ($LASTEXITCODE -ne 0 -or $nodeMajor -lt 20) {
    throw '[FRAMEWORK_WEBGL_SMOKE_TOOL_BLOCKED] Playwright 1.62.1 要求本门禁使用 Node.js 20 或更高版本。'
}

$toolRoot = Join-Path $PSScriptRoot 'WebGLSmoke'
$lockPath = Join-Path $toolRoot 'package-lock.json'
if (-not (Test-Path -LiteralPath $lockPath -PathType Leaf)) {
    throw "WebGL 冒烟工具缺少 package-lock.json：$lockPath。"
}

Push-Location $toolRoot
try {
    & $npmCommand.Source ci --ignore-scripts --no-audit --no-fund
    if ($LASTEXITCODE -ne 0) {
        throw "npm ci 恢复 Playwright 失败，退出码：$LASTEXITCODE。"
    }

    $packagePath = Join-Path $toolRoot 'node_modules\playwright\package.json'
    $package = Get-Content -LiteralPath $packagePath -Raw | ConvertFrom-Json
    if ($package.name -ne 'playwright' -or $package.version -ne '1.62.1') {
        throw "Playwright 版本漂移：$($package.name) $($package.version)。"
    }

    & $nodeCommand.Source `
        (Join-Path $toolRoot 'node_modules\playwright\cli.js') `
        install chromium
    if ($LASTEXITCODE -ne 0) {
        throw "Playwright Chromium 恢复失败，退出码：$LASTEXITCODE。"
    }
}
finally {
    Pop-Location
}

Write-Output '[FRAMEWORK_WEBGL_SMOKE_TOOL_READY] playwright=1.62.1 browser=chromium'

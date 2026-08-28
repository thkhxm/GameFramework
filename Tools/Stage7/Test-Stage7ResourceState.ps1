[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$resourceStateScript = Join-Path $PSScriptRoot 'Stage7ResourceState.ps1'
if (-not (Test-Path -LiteralPath $resourceStateScript -PathType Leaf)) {
    throw "缺少阶段7资源状态契约实现：$resourceStateScript。"
}
. $resourceStateScript

$testRoot = Join-Path $resolvedProject 'Artifacts\Stage7\Tests'
New-Item -ItemType Directory -Path $testRoot -Force | Out-Null
$resolvedTestRoot = (Resolve-Path -LiteralPath $testRoot).Path.TrimEnd(
    [IO.Path]::DirectorySeparatorChar,
    [IO.Path]::AltDirectorySeparatorChar)
$caseRoot = Join-Path $resolvedTestRoot ([Guid]::NewGuid().ToString('N'))
$expectedVersion = 'stage7-resource-state-contract'

try {
    New-Item -ItemType Directory -Path $caseRoot | Out-Null
    $ledgerPath = New-Stage7HistoricalResourceLedgerFixture `
        -StateRoot $caseRoot `
        -ExpectedBuiltInVersion $expectedVersion

    $historicalLedgerRejected = $false
    try {
        Assert-Stage7OfflineResourceLedgerCanonical `
            -StateRoot $caseRoot `
            -ExpectedBuiltInVersion $expectedVersion | Out-Null
    }
    catch {
        if ($_.Exception.Message -notlike '*未把历史账本原子替换为当前内置六包版本*') {
            throw "阶段7历史账本应因版本与回滚指针不规范而失败，但得到意外错误：$($_.Exception.Message)"
        }
        $historicalLedgerRejected = $true
    }
    if (-not $historicalLedgerRejected) {
        throw '阶段7历史账本未被 canonical 契约拒绝。'
    }

    $packageNames = @(
        'BootstrapPackage',
        'CodePackage',
        'ConfigPackage',
        'LocalizationPackage',
        'ContentPackage',
        'PlatformPackage'
    )
    $canonicalDocument = [ordered]@{
        schemaVersion = 1
        packages = @($packageNames | ForEach-Object {
                [ordered]@{
                    packageName = $_
                    currentVersion = $expectedVersion
                    previousStableVersion = ''
                }
            })
    }
    $canonicalJson = $canonicalDocument | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText(
        $ledgerPath,
        $canonicalJson + [Environment]::NewLine,
        [Text.UTF8Encoding]::new($false))

    Assert-Stage7OfflineResourceLedgerCanonical `
        -StateRoot $caseRoot `
        -ExpectedBuiltInVersion $expectedVersion | Out-Null
}
finally {
    if (Test-Path -LiteralPath $caseRoot -PathType Container) {
        $resolvedCaseRoot = (Resolve-Path -LiteralPath $caseRoot).Path.TrimEnd(
            [IO.Path]::DirectorySeparatorChar,
            [IO.Path]::AltDirectorySeparatorChar)
        $allowedPrefix = $resolvedTestRoot + [IO.Path]::DirectorySeparatorChar
        if (-not $resolvedCaseRoot.StartsWith(
                $allowedPrefix,
                [StringComparison]::OrdinalIgnoreCase) -or
            $resolvedCaseRoot -eq $resolvedTestRoot) {
            throw "阶段7资源状态自测临时目录越出固定测试根，拒绝删除：$resolvedCaseRoot。"
        }
        Remove-Item -LiteralPath $resolvedCaseRoot -Recurse -Force
    }
}

Write-Output '[FRAMEWORK_STAGE7_RESOURCE_STATE_TEST_READY] 阶段7历史账本拒绝与 Offline 六包 canonical 替换契约通过。'

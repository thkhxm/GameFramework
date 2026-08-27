[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$ResultPath,

    [Parameter(Mandatory = $true)]
    [ValidateSet('EditMode', 'PlayMode')]
    [string]$ExpectedPlatform,

    [Parameter(Mandatory = $true)]
    [DateTimeOffset]$NotBeforeUtc,

    [ValidateRange(1, [int]::MaxValue)]
    [int]$MinimumTotal = 1,

    [string[]]$RequiredSkippedFullName = @()
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

if (-not (Test-Path -LiteralPath $ResultPath -PathType Leaf)) {
    throw "NUnit 结果文件不存在：$ResultPath。"
}

$resultFile = Get-Item -LiteralPath $ResultPath
if ($resultFile.Length -le 0) {
    throw "NUnit 结果文件为空：$($resultFile.FullName)。"
}

if ($resultFile.LastWriteTimeUtc -lt $NotBeforeUtc.UtcDateTime) {
    throw (
        "NUnit 结果不是本轮新鲜证据：文件时间为 {0:o}，本轮起点为 {1:o}。" -f
        $resultFile.LastWriteTimeUtc,
        $NotBeforeUtc.UtcDateTime)
}

try {
    [xml]$document = Get-Content -LiteralPath $resultFile.FullName -Raw
}
catch {
    throw "NUnit 结果不是有效 XML：$($resultFile.FullName)。$($_.Exception.Message)"
}

$run = $document.'test-run'
if ($null -eq $run) {
    throw "NUnit 结果缺少 test-run 根节点：$($resultFile.FullName)。"
}

foreach ($attributeName in @(
        'testcasecount',
        'total',
        'passed',
        'failed',
        'inconclusive',
        'skipped')) {
    $attribute = $run.Attributes[$attributeName]
    $parsed = 0
    if ($null -eq $attribute -or
        -not [int]::TryParse($attribute.Value, [ref]$parsed) -or
        $parsed -lt 0) {
        throw "NUnit test-run 的 $attributeName 不是有效非负整数。"
    }
}

$total = [int]$run.total
$testCaseCount = [int]$run.testcasecount
$passed = [int]$run.passed
$failed = [int]$run.failed
$inconclusive = [int]$run.inconclusive
$skipped = [int]$run.skipped
if ($total -lt $MinimumTotal) {
    throw "NUnit 用例总数不足：期望至少 $MinimumTotal，实际 $total。"
}

if ($testCaseCount -ne $total) {
    throw "NUnit testcasecount 与 total 不一致：testcasecount=$testCaseCount total=$total。"
}

if ($failed -ne 0 -or $inconclusive -ne 0) {
    throw "NUnit 结果未通过：failed=$failed inconclusive=$inconclusive。"
}

if (($passed + $failed + $inconclusive + $skipped) -ne $total) {
    throw (
        "NUnit 汇总计数不守恒：total=$total passed=$passed failed=$failed " +
        "inconclusive=$inconclusive skipped=$skipped。")
}

$platformProperties = @($run.SelectNodes(
        "/test-run/test-suite/properties/property[@name='platform']"))
if ($platformProperties.Count -ne 1 -or
    $platformProperties[0].GetAttribute('value') -cne $ExpectedPlatform) {
    $actualPlatforms = @($platformProperties | ForEach-Object { $_.GetAttribute('value') })
    throw (
        "NUnit 平台证据不匹配：期望 $ExpectedPlatform，实际 " +
        "[$($actualPlatforms -join ',')]。")
}

$testCases = @($run.SelectNodes('//test-case'))
if ($testCases.Count -ne $total) {
    throw "NUnit test-case 节点数与 total 不一致：节点=$($testCases.Count) total=$total。"
}

$unknownResults = @($testCases | Where-Object {
        $_.GetAttribute('result') -notin @('Passed', 'Failed', 'Inconclusive', 'Skipped')
    })
if ($unknownResults.Count -gt 0) {
    $unknownNames = @($unknownResults | ForEach-Object { $_.GetAttribute('fullname') })
    throw "NUnit 包含未知用例结果：$($unknownNames -join '；')。"
}

$actualResultCounts = @{}
foreach ($resultName in @('Passed', 'Failed', 'Inconclusive', 'Skipped')) {
    $actualResultCounts[$resultName] = @($testCases | Where-Object {
            $_.GetAttribute('result') -eq $resultName
        }).Count
}
if ($actualResultCounts.Passed -ne $passed -or
    $actualResultCounts.Failed -ne $failed -or
    $actualResultCounts.Inconclusive -ne $inconclusive -or
    $actualResultCounts.Skipped -ne $skipped) {
    throw (
        'NUnit 用例节点结果与汇总不一致：' +
        "passed=$($actualResultCounts.Passed)/$passed " +
        "failed=$($actualResultCounts.Failed)/$failed " +
        "inconclusive=$($actualResultCounts.Inconclusive)/$inconclusive " +
        "skipped=$($actualResultCounts.Skipped)/$skipped。")
}

$actualSkipped = @($testCases |
        Where-Object { $_.GetAttribute('result') -eq 'Skipped' } |
        ForEach-Object { $_.GetAttribute('fullname') } |
        Sort-Object)
$requiredSkipped = @($RequiredSkippedFullName | Sort-Object)
if ($actualSkipped.Count -ne $skipped) {
    throw "NUnit 忽略用例节点数与汇总不一致：节点=$($actualSkipped.Count) skipped=$skipped。"
}

$uniqueRequiredSkipped = @($requiredSkipped | Select-Object -Unique)
if ($requiredSkipped.Count -ne $uniqueRequiredSkipped.Count) {
    throw 'NUnit 忽略用例白名单包含重复项。'
}

$skipDifferences = @(Compare-Object `
        -ReferenceObject $requiredSkipped `
        -DifferenceObject $actualSkipped)
if ($actualSkipped.Count -ne $requiredSkipped.Count -or
    $skipDifferences.Count -gt 0) {
    throw (
        "NUnit 忽略用例不符合精确白名单：期望 [$($requiredSkipped -join '；')]，" +
        "实际 [$($actualSkipped -join '；')]。")
}

Write-Output (
    "[NUNIT_REPORT_READY] platform=$ExpectedPlatform total=$total passed=$passed " +
    "skipped=$skipped path=$($resultFile.FullName)")

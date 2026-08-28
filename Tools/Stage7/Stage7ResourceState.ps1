Set-StrictMode -Version Latest

function New-Stage7HistoricalResourceLedgerFixture {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$StateRoot,
        [Parameter(Mandatory = $true)][string]$ExpectedBuiltInVersion
    )

    if ([string]::IsNullOrWhiteSpace($ExpectedBuiltInVersion)) {
        throw '阶段7历史账本夹具要求明确的 Player 内置资源版本。'
    }

    $resolvedStateRoot = [IO.Path]::GetFullPath($StateRoot)
    $ledgerDirectory = Join-Path $resolvedStateRoot 'ResourceVersions'
    New-Item -ItemType Directory -Path $ledgerDirectory -Force | Out-Null
    $ledgerPath = Join-Path $ledgerDirectory 'package-versions.json'
    if (Test-Path -LiteralPath $ledgerPath) {
        throw "阶段7历史账本夹具目标已存在，拒绝覆盖：$ledgerPath。"
    }

    $packageNames = @(
        'BootstrapPackage',
        'CodePackage',
        'ConfigPackage',
        'LocalizationPackage',
        'ContentPackage',
        'PlatformPackage'
    )
    $packages = for ($index = 0; $index -lt $packageNames.Count; $index++) {
        [ordered]@{
            packageName = $packageNames[$index]
            currentVersion = 'stage7-historical-current-{0:D2}' -f ($index + 1)
            previousStableVersion = 'stage7-historical-previous-{0:D2}' -f ($index + 1)
        }
    }
    $document = [ordered]@{
        schemaVersion = 1
        packages = $packages
    }
    $json = $document | ConvertTo-Json -Depth 6
    [IO.File]::WriteAllText(
        $ledgerPath,
        $json + [Environment]::NewLine,
        [Text.UTF8Encoding]::new($false))
    return $ledgerPath
}

function Assert-Stage7OfflineResourceLedgerCanonical {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)][string]$StateRoot,
        [Parameter(Mandatory = $true)][string]$ExpectedBuiltInVersion
    )

    $ledgerPath = Join-Path `
        ([IO.Path]::GetFullPath($StateRoot)) `
        'ResourceVersions\package-versions.json'
    if (-not (Test-Path -LiteralPath $ledgerPath -PathType Leaf)) {
        throw "阶段7 Offline Player 未生成资源版本账本：$ledgerPath。"
    }

    try {
        $document = Get-Content -LiteralPath $ledgerPath -Raw -Encoding UTF8 |
            ConvertFrom-Json -Depth 8
    }
    catch {
        throw "阶段7 Offline Player 资源版本账本无法解析：$ledgerPath；$($_.Exception.Message)"
    }

    $expectedNames = @(
        'BootstrapPackage',
        'CodePackage',
        'ConfigPackage',
        'LocalizationPackage',
        'ContentPackage',
        'PlatformPackage'
    )
    $packages = @($document.packages)
    if ([int]$document.schemaVersion -ne 1 -or
        $packages.Count -ne $expectedNames.Count -or
        @($packages | Where-Object {
                [string]$_.currentVersion -cne $ExpectedBuiltInVersion -or
                -not [string]::IsNullOrEmpty([string]$_.previousStableVersion)
            }).Count -ne 0) {
        throw '阶段7 Offline Player 未把历史账本原子替换为当前内置六包版本，或仍保留历史回滚指针。'
    }

    $actualNames = @($packages | ForEach-Object { [string]$_.packageName })
    if (Compare-Object -ReferenceObject $expectedNames -DifferenceObject $actualNames -CaseSensitive) {
        throw '阶段7 Offline Player 资源版本账本的六包名称集合不正确。'
    }

    return (Resolve-Path -LiteralPath $ledgerPath).Path
}

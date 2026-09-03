[CmdletBinding()]
param(
    [string]$CatalogPath = (Join-Path $PSScriptRoot '..\..\ThirdPartySdk\catalog\sdk-catalog.json'),

    [string]$LockPath = (Join-Path $PSScriptRoot '..\..\ThirdPartySdk\locks\sdk-none.sdk-lock.json'),

    [string]$CachePath = (Join-Path $PSScriptRoot '..\..\Library\TGF\SdkCache\official'),

    [string[]]$ArtifactId = @(),

    [switch]$Offline,

    [ValidateRange(1, 1800)]
    [int]$TimeoutSeconds = 300
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SdkTooling.Common.ps1')

function Receive-VerifiedArtifact
{
    param(
        [Parameter(Mandatory = $true)]
        [System.Collections.IDictionary]$Artifact,

        [Parameter(Mandatory = $true)]
        [string]$DestinationPath,

        [Parameter(Mandatory = $true)]
        [int]$RequestTimeoutSeconds
    )

    $temporaryPath = "$DestinationPath.$([Guid]::NewGuid().ToString('N')).download"
    $handler = [System.Net.Http.HttpClientHandler]::new()
    $handler.AllowAutoRedirect = $true
    $client = [System.Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds($RequestTimeoutSeconds)
    $client.DefaultRequestHeaders.UserAgent.ParseAdd('TGF-SDK-Artifact-Restore/1.0')
    $response = $null
    $sourceStream = $null
    $destinationStream = $null
    $algorithm = $null
    try
    {
        $response = $client.GetAsync([string]$Artifact.sourceUri, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
        if (-not $response.IsSuccessStatusCode)
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_HTTP' -Message "下载 $($Artifact.id) 失败，HTTP $([int]$response.StatusCode)。"
        }
        if ($response.RequestMessage.RequestUri.Scheme -ne 'https')
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_REDIRECT' -Message "工件 $($Artifact.id) 最终重定向不是 HTTPS。"
        }
        if ($null -ne $response.Content.Headers.ContentLength -and [long]$response.Content.Headers.ContentLength -ne [long]$Artifact.length)
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_LENGTH_DRIFT' -Message "工件 $($Artifact.id) 的 HTTP Content-Length 漂移。"
        }

        $sourceStream = $response.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
        $destinationStream = [System.IO.File]::Open($temporaryPath, [System.IO.FileMode]::CreateNew, [System.IO.FileAccess]::Write, [System.IO.FileShare]::None)
        $algorithm = [System.Security.Cryptography.SHA256]::Create()
        $buffer = [byte[]]::new(1048576)
        [long]$length = 0
        while (($read = $sourceStream.Read($buffer, 0, $buffer.Length)) -gt 0)
        {
            $destinationStream.Write($buffer, 0, $read)
            [void]$algorithm.TransformBlock($buffer, 0, $read, $null, 0)
            $length += $read
        }
        [void]$algorithm.TransformFinalBlock([byte[]]::new(0), 0, 0)
        $destinationStream.Flush($true)
        $destinationStream.Dispose()
        $destinationStream = $null
        $actualSha256 = [Convert]::ToHexString($algorithm.Hash).ToLowerInvariant()
        if ($length -ne [long]$Artifact.length)
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_LENGTH_DRIFT' -Message "工件 $($Artifact.id) 长度漂移；期望 $($Artifact.length)，实际 $length。"
        }
        if ($actualSha256 -cne [string]$Artifact.sha256)
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_HASH_DRIFT' -Message "工件 $($Artifact.id) 摘要漂移；期望 $($Artifact.sha256)，实际 $actualSha256。"
        }

        try
        {
            [System.IO.File]::Move($temporaryPath, $DestinationPath, $false)
        }
        catch [System.IO.IOException]
        {
            $concurrent = Test-ArtifactFile -Path $DestinationPath -ExpectedLength ([long]$Artifact.length) -ExpectedSha256 ([string]$Artifact.sha256)
            if (-not $concurrent.Matches)
            {
                throw
            }
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
    finally
    {
        if ($null -ne $algorithm)
        {
            $algorithm.Dispose()
        }
        if ($null -ne $destinationStream)
        {
            $destinationStream.Dispose()
        }
        if ($null -ne $sourceStream)
        {
            $sourceStream.Dispose()
        }
        if ($null -ne $response)
        {
            $response.Dispose()
        }
        $client.Dispose()
        $handler.Dispose()
        if (Test-Path -LiteralPath $temporaryPath)
        {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
}

try
{
    $lockInfo = Import-SdkLock -Path $LockPath -CatalogPath $CatalogPath
    $requestedIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($id in $ArtifactId)
    {
        Assert-NonEmptyString -Value $id -JsonPath '-ArtifactId'
        if (-not $requestedIds.Add($id))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "重复的 -ArtifactId：$id"
        }
    }

    $lockedIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($artifact in $lockInfo.Lock.artifacts)
    {
        [void]$lockedIds.Add([string]$artifact.id)
    }
    foreach ($id in $requestedIds)
    {
        if (-not $lockedIds.Contains($id))
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_NOT_LOCKED' -Message "请求的工件不在当前 lock：$id"
        }
    }

    $selectedArtifacts = @($lockInfo.Lock.artifacts | Where-Object { $requestedIds.Count -eq 0 -or $requestedIds.Contains([string]$_.id) })
    $results = [System.Collections.Generic.List[object]]::new()
    foreach ($artifact in $selectedArtifacts)
    {
        $destinationPath = Get-SafeChildPath -RootPath $CachePath -LeafName ([string]$artifact.fileName)
        $check = Test-ArtifactFile -Path $destinationPath -ExpectedLength ([long]$artifact.length) -ExpectedSha256 ([string]$artifact.sha256)
        $state = 'existing'
        if ($check.Exists -and -not $check.Matches)
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_HASH_DRIFT' -Message "缓存工件 $($artifact.id) 与 lock 不匹配：$destinationPath"
        }
        if (-not $check.Exists)
        {
            if ($Offline)
            {
                Throw-SdkToolingError -Code 'SDK_ARTIFACT_MISSING_OFFLINE' -Message "离线模式缺少工件：$($artifact.id)"
            }
            [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($destinationPath)) | Out-Null
            Receive-VerifiedArtifact -Artifact $artifact -DestinationPath $destinationPath -RequestTimeoutSeconds $TimeoutSeconds
            $check = Test-ArtifactFile -Path $destinationPath -ExpectedLength ([long]$artifact.length) -ExpectedSha256 ([string]$artifact.sha256)
            if (-not $check.Matches)
            {
                Throw-SdkToolingError -Code 'SDK_ARTIFACT_POST_VERIFY' -Message "工件落盘后复验失败：$($artifact.id)"
            }
            $state = 'downloaded'
        }

        $receipt = [ordered]@{
            artifactId = [string]$artifact.id
            catalogSha256 = [string]$lockInfo.Lock.catalogSha256
            fileName = [string]$artifact.fileName
            format = [string]$artifact.format
            length = [long]$artifact.length
            license = [string]$artifact.license
            lockSha256 = [string]$lockInfo.Record.Sha256
            restoreRole = [string]$artifact.restoreRole
            schemaVersion = 1
            sha256 = [string]$artifact.sha256
            sourceCommit = [string]$artifact.sourceCommit
            sourceUri = [string]$artifact.sourceUri
            version = [string]$artifact.version
        }
        $receiptPath = "$destinationPath.receipt.json"
        Write-AtomicBytes -Path $receiptPath -Bytes (Get-CanonicalJsonBytes -Value $receipt)
        $results.Add([ordered]@{
            artifactId = [string]$artifact.id
            fileName = [string]$artifact.fileName
            length = [long]$check.Length
            receiptSha256 = Get-FileSha256Hex -Path $receiptPath
            sha256 = [string]$check.Sha256
            state = $state
        })
    }

    $summary = [ordered]@{
        artifacts = $results.ToArray()
        cachePath = [System.IO.Path]::GetFullPath($CachePath)
        lockSha256 = [string]$lockInfo.Record.Sha256
        mode = $(if ($Offline) { 'offline-verify' } else { 'restore' })
        schemaVersion = 1
        status = 'ok'
    }
    ConvertTo-CanonicalJsonText -Value $summary
}
catch
{
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}

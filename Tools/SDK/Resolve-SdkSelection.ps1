[CmdletBinding(DefaultParameterSetName = 'Write')]
param(
    [string]$CatalogPath = (Join-Path $PSScriptRoot '..\..\ThirdPartySdk\catalog\sdk-catalog.json'),

    [string]$SelectionPath = (Join-Path $PSScriptRoot '..\..\ThirdPartySdk\selections\sdk-none.json'),

    [Parameter(ParameterSetName = 'Write')]
    [string]$OutputPath,

    [Parameter(Mandatory = $true, ParameterSetName = 'Verify')]
    [string]$VerifyLockPath
)

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'SdkTooling.Common.ps1')

try
{
    $result = Resolve-SdkGraph -CatalogPath $CatalogPath -SelectionPath $SelectionPath
    if ($PSCmdlet.ParameterSetName -eq 'Verify')
    {
        $existing = Import-SdkLock -Path $VerifyLockPath -CatalogPath $CatalogPath
        if (-not (Test-ByteArrayEqual -Left $result.Bytes -Right $existing.Record.Bytes))
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_DRIFT' -Message "现有 lock 与当前 catalog/selection 的规范化结果不同：$VerifyLockPath"
        }

        $summary = [ordered]@{
            lockPath = $existing.Record.Path
            lockSha256 = $existing.Record.Sha256
            mode = 'verified'
            sdkGraphSha256 = $result.SdkGraphSha256
            selectionId = $result.Lock.selectionId
            status = 'ok'
        }
        ConvertTo-CanonicalJsonText -Value $summary
        exit 0
    }

    if ([string]::IsNullOrWhiteSpace($OutputPath))
    {
        $repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
        $OutputPath = Join-Path $repositoryRoot "ThirdPartySdk\locks\$($result.Lock.selectionId).sdk-lock.json"
    }

    Write-AtomicBytes -Path $OutputPath -Bytes $result.Bytes
    $resolvedOutputPath = (Resolve-Path -LiteralPath $OutputPath).Path
    $summary = [ordered]@{
        lockPath = $resolvedOutputPath
        lockSha256 = $result.Sha256
        mode = 'written'
        sdkGraphSha256 = $result.SdkGraphSha256
        selectionId = $result.Lock.selectionId
        status = 'ok'
    }
    ConvertTo-CanonicalJsonText -Value $summary
}
catch
{
    [Console]::Error.WriteLine($_.Exception.Message)
    exit 1
}

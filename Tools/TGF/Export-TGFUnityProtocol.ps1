[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory,
    [string]$ServerRoot,
    [string]$GoOutputDirectory,
    [string]$GoManifestOutput,
    [switch]$CheckServerOutputs
)

$ErrorActionPreference = 'Stop'

$inputOptions = @{ ServerRoot=$ServerRoot; GoOutputDirectory=$GoOutputDirectory; GoManifestOutput=$GoManifestOutput }
$layout = & "$PSScriptRoot/Get-TGFProtocolLayout.ps1" @inputOptions
$resolvedOutput = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
New-Item -ItemType Directory -Path $resolvedOutput -Force | Out-Null
& "$PSScriptRoot/Generate-TGFProtocol.ps1" @inputOptions -Check:$CheckServerOutputs -CSharpOutputDirectory $resolvedOutput | Out-Host

$artifacts = [ordered]@{}
foreach ($file in $layout.Files) {
    if (!$file.Shared) { $artifacts[$file.CSharp] = Join-Path $resolvedOutput $file.CSharp }
}
$exportSources = [ordered]@{
    'ProtocolManifest.json' = Join-Path $layout.Protocol 'ProtocolManifest.json'
    'ProtocolManifest.sha256' = Join-Path $layout.Protocol 'ProtocolManifest.sha256'
}
foreach ($file in $layout.Files) { $exportSources[$file.Name] = $file.Path }
$exportSources[$layout.Descriptor] = Join-Path (Join-Path $layout.Protocol 'generated') $layout.Descriptor
$exportSources['unity.dependencies.json'] = $layout.Dependencies
foreach ($entry in $exportSources.GetEnumerator()) {
    $destination = Join-Path $resolvedOutput $entry.Key
    Copy-Item -LiteralPath $entry.Value -Destination $destination -Force
    $artifacts[$entry.Key] = $destination
}

$digestLines = foreach ($entry in $artifacts.GetEnumerator()) {
    if (-not (Test-Path -LiteralPath $entry.Value -PathType Leaf)) {
        throw "Unity 协议导出缺少文件：$($entry.Value)"
    }
    $digest = (Get-FileHash -LiteralPath $entry.Value -Algorithm SHA256).Hash.ToLowerInvariant()
    "$digest  $($entry.Key)"
}
$bundleDigest = Join-Path $resolvedOutput 'ProtocolBundle.sha256'
[System.IO.File]::WriteAllText(
    $bundleDigest,
    (($digestLines -join "`n") + "`n"),
    [System.Text.UTF8Encoding]::new($false))

Write-Output "[TGF_UNITY_PROTOCOL_EXPORTED] $resolvedOutput"

[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$OutputDirectory
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$serverRoot = Join-Path $repositoryRoot 'Server\TGFReference'
$protocolRoot = Join-Path $serverRoot 'protocol'
$resolvedOutput = [System.IO.Path]::GetFullPath($OutputDirectory)

New-Item -ItemType Directory -Path $resolvedOutput -Force | Out-Null
& (Join-Path $PSScriptRoot 'Generate-TGFProtocol.ps1') -CSharpOutputDirectory $resolvedOutput | Out-Host

$artifacts = [ordered]@{
    'FrameworkProtocol.cs'       = Join-Path $resolvedOutput 'FrameworkProtocol.cs'
    'ProtocolManifest.json'      = Join-Path $resolvedOutput 'ProtocolManifest.json'
    'ProtocolManifest.sha256'    = Join-Path $resolvedOutput 'ProtocolManifest.sha256'
    'framework_protocol.proto'   = Join-Path $resolvedOutput 'framework_protocol.proto'
    'framework_protocol.pb'      = Join-Path $resolvedOutput 'framework_protocol.pb'
    'unity.dependencies.json'    = Join-Path $resolvedOutput 'unity.dependencies.json'
}

Copy-Item -LiteralPath (Join-Path $protocolRoot 'ProtocolManifest.json') -Destination $artifacts['ProtocolManifest.json'] -Force
Copy-Item -LiteralPath (Join-Path $protocolRoot 'ProtocolManifest.sha256') -Destination $artifacts['ProtocolManifest.sha256'] -Force
Copy-Item -LiteralPath (Join-Path $protocolRoot 'schema\framework_protocol.proto') -Destination $artifacts['framework_protocol.proto'] -Force
Copy-Item -LiteralPath (Join-Path $protocolRoot 'generated\framework_protocol.pb') -Destination $artifacts['framework_protocol.pb'] -Force
Copy-Item -LiteralPath (Join-Path $protocolRoot 'unity.dependencies.json') -Destination $artifacts['unity.dependencies.json'] -Force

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

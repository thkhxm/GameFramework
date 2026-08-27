[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$serverRoot = Join-Path $repositoryRoot 'Server\TGFReference'
$generatedFiles = @(
    (Join-Path $serverRoot 'protocol\generated\framework_protocol.pb'),
    (Join-Path $serverRoot 'protocol\ProtocolManifest.json'),
    (Join-Path $serverRoot 'protocol\ProtocolManifest.sha256'),
    (Join-Path $serverRoot 'internal\api\protocolpb\framework_protocol.pb.go'),
    (Join-Path $serverRoot 'internal\api\protocol_manifest_gen.go')
)

& (Join-Path $PSScriptRoot 'Generate-TGFProtocol.ps1') | Out-Host
$before = @{}
foreach ($file in $generatedFiles) {
    if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "缺少生成文件：$file"
    }
    $before[$file] = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
}

& (Join-Path $PSScriptRoot 'Generate-TGFProtocol.ps1') | Out-Host
foreach ($file in $generatedFiles) {
    $after = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    if ($after -ne $before[$file]) {
        throw "协议生成不确定：$file"
    }
}

Write-Output '[TGF_PROTOCOL_DETERMINISTIC]'

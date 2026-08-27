[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$target = Join-Path $repositoryRoot 'Server\TGFReference'
if (Test-Path -LiteralPath $target) {
    throw "为保护现有文件，初始化只接受不存在的目标目录：$target"
}

$toolchain = & (Join-Path $PSScriptRoot 'Get-TGFValidatedToolchain.ps1')
& $toolchain.TGFCTL init `
    --module 'example.com/tgf/framework-server' `
    --dir $target `
    --profile 'single' `
    --data 'none' `
    --protocol 'websocket' `
    --deploy 'local' `
    --security 'dev-generated' `
    --tgf-version 'latest'
if ($LASTEXITCODE -ne 0) {
    throw "tgfctl init 失败，退出码 $LASTEXITCODE"
}

& $toolchain.TGFCTL verify --dir $target
if ($LASTEXITCODE -ne 0) {
    throw "tgfctl verify 失败，退出码 $LASTEXITCODE"
}

Write-Output '[TGF_REFERENCE_INITIALIZED]'

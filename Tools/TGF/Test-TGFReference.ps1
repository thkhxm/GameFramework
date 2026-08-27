[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$serverRoot = Join-Path $repositoryRoot 'Server\TGFReference'
$scaffoldPath = Join-Path $serverRoot '.tgf-scaffold.json'
$localEnvironmentPath = Join-Path $serverRoot '.env.dev'

if (-not (Test-Path -LiteralPath $serverRoot -PathType Container)) {
    throw "TGF 参考服务器不存在：$serverRoot"
}
if (-not (Test-Path -LiteralPath $scaffoldPath -PathType Leaf)) {
    throw "缺少 tgfctl 脚手架清单：$scaffoldPath"
}
if (-not (Test-Path -LiteralPath $localEnvironmentPath -PathType Leaf)) {
    throw '缺少 dev-generated 生成的本地 .env.dev；不得用空密钥绕过鉴权。'
}

$scaffold = Get-Content -LiteralPath $scaffoldPath -Raw | ConvertFrom-Json
$expected = [ordered]@{
    generator  = 'v2.2.0'
    module     = 'example.com/tgf/framework-server'
    profile    = 'single'
    data       = 'none'
    protocol   = 'websocket'
    deploy     = 'local'
    security   = 'dev-generated'
    tgfVersion = 'v2.2.0'
}
foreach ($entry in $expected.GetEnumerator()) {
    if ($scaffold.($entry.Key) -ne $entry.Value) {
        throw "脚手架参数 $($entry.Key) 异常，要求 $($entry.Value)，实际 $($scaffold.($entry.Key))"
    }
}

Push-Location $repositoryRoot
try {
    & git check-ignore --quiet -- 'Server/TGFReference/.env.dev'
    if ($LASTEXITCODE -ne 0) {
        throw '.env.dev 未被 Git 忽略。'
    }
} finally {
    Pop-Location
}

$toolchain = & (Join-Path $PSScriptRoot 'Get-TGFValidatedToolchain.ps1')
& (Join-Path $PSScriptRoot 'Test-TGFProtocolDeterminism.ps1') | Out-Host
& (Join-Path $PSScriptRoot 'Test-TGFUnityDependency.ps1') | Out-Host
& (Join-Path $PSScriptRoot 'Test-TGFUnityProtocolExport.ps1') | Out-Host

Push-Location $serverRoot
try {
    & go mod tidy
    if ($LASTEXITCODE -ne 0) {
        throw "go mod tidy 失败，退出码 $LASTEXITCODE"
    }
    & go test ./...
    if ($LASTEXITCODE -ne 0) {
        throw "go test ./... 失败，退出码 $LASTEXITCODE"
    }
    & go build ./...
    if ($LASTEXITCODE -ne 0) {
        throw "go build ./... 失败，退出码 $LASTEXITCODE"
    }
    & go vet ./...
    if ($LASTEXITCODE -ne 0) {
        throw "go vet ./... 失败，退出码 $LASTEXITCODE"
    }

    $module = & go list -m -json 'github.com/thkhxm/tgf/v2' | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) {
        throw "go list -m 来源检查失败，退出码 $LASTEXITCODE"
    }
    if ($module.Version -ne 'v2.2.0' -or $module.Main -eq $true -or $null -ne $module.Replace) {
        throw "TGF 模块来源异常：Version=$($module.Version) Main=$($module.Main) Replace=$($module.Replace)"
    }
} finally {
    Pop-Location
}

& $toolchain.TGFCTL verify --dir $serverRoot
if ($LASTEXITCODE -ne 0) {
    throw "tgfctl verify 失败，退出码 $LASTEXITCODE"
}

& (Join-Path $PSScriptRoot 'Test-TGFProtocolSmoke.ps1') | Out-Host

Write-Output "[TGF_REFERENCE_READY] Go=$($toolchain.GoVersion) TGF=$($scaffold.tgfVersion) tgfctl=$($toolchain.TGFCTLVersion) protoc=$($toolchain.ProtocVersion) protoc-gen-go=$($toolchain.ProtocGenGoVersion)"

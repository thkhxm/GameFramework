[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$expectedGoVersion = 'go1.26.4'
$expectedTGFCTLVersion = 'tgfctl v2.2.0'
$expectedProtocVersion = 'libprotoc 36.0'
$expectedProtocGenGoVersion = 'protoc-gen-go.exe v1.36.11'
$protocArchiveSHA256 = '510fb2369a4720adb457783768c5e1481a0e1137d9e7694478dfe9b8fe445dc1'
$protocArchiveURL = 'https://github.com/protocolbuffers/protobuf/releases/download/v36.0/protoc-36.0-win64.zip'

$toolRoot = Join-Path $PSScriptRoot '.cache\toolchain'
$protocArchive = Join-Path $toolRoot 'protoc-36.0-win64.zip'
$protocRoot = Join-Path $toolRoot 'protoc-36.0-win64'
$protoc = Join-Path $protocRoot 'bin\protoc.exe'
$pluginBin = Join-Path $toolRoot 'go-bin'
$protocGenGo = Join-Path $pluginBin 'protoc-gen-go.exe'

$goVersionOutput = (& go version).Trim()
if ($LASTEXITCODE -ne 0 -or $goVersionOutput -notmatch "\b$([regex]::Escape($expectedGoVersion))\b") {
    throw "Go 版本异常，要求 $expectedGoVersion，实际输出：$goVersionOutput"
}

$goBin = (& go env GOBIN).Trim()
if (-not $goBin) {
    $goBin = Join-Path (& go env GOPATH).Trim() 'bin'
}

& go install 'github.com/thkhxm/tgf/v2/cmd/tgfctl@latest'
if ($LASTEXITCODE -ne 0) {
    throw '从官方 Go 模块安装 tgfctl 失败。'
}
$tgfctl = Join-Path $goBin 'tgfctl.exe'
if (-not (Test-Path -LiteralPath $tgfctl -PathType Leaf)) {
    throw "找不到 tgfctl：$tgfctl"
}
$tgfctlVersion = (& $tgfctl version).Trim()
if ($LASTEXITCODE -ne 0 -or $tgfctlVersion -ne $expectedTGFCTLVersion) {
    throw "tgfctl 版本异常，要求 $expectedTGFCTLVersion，实际输出：$tgfctlVersion"
}

New-Item -ItemType Directory -Path $toolRoot -Force | Out-Null
if (Test-Path -LiteralPath $protocArchive -PathType Leaf) {
    $actualArchiveSHA256 = (Get-FileHash -LiteralPath $protocArchive -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualArchiveSHA256 -ne $protocArchiveSHA256) {
        throw "现有 protoc 压缩包摘要异常：$protocArchive"
    }
} else {
    $downloadPath = "$protocArchive.download"
    if (Test-Path -LiteralPath $downloadPath -PathType Leaf) {
        Remove-Item -LiteralPath $downloadPath -Force
    }
    Invoke-WebRequest -Uri $protocArchiveURL -OutFile $downloadPath
    $actualArchiveSHA256 = (Get-FileHash -LiteralPath $downloadPath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($actualArchiveSHA256 -ne $protocArchiveSHA256) {
        Remove-Item -LiteralPath $downloadPath -Force
        throw "下载的 protoc 压缩包摘要异常，要求 $protocArchiveSHA256，实际 $actualArchiveSHA256"
    }
    Move-Item -LiteralPath $downloadPath -Destination $protocArchive
}

if (-not (Test-Path -LiteralPath $protoc -PathType Leaf)) {
    New-Item -ItemType Directory -Path $protocRoot -Force | Out-Null
    Expand-Archive -LiteralPath $protocArchive -DestinationPath $protocRoot -Force
}
$protocVersion = (& $protoc --version).Trim()
if ($LASTEXITCODE -ne 0 -or $protocVersion -ne $expectedProtocVersion) {
    throw "protoc 版本异常，要求 $expectedProtocVersion，实际输出：$protocVersion"
}

New-Item -ItemType Directory -Path $pluginBin -Force | Out-Null
$previousGoBin = $env:GOBIN
try {
    $env:GOBIN = $pluginBin
    & go install 'google.golang.org/protobuf/cmd/protoc-gen-go@v1.36.11'
    if ($LASTEXITCODE -ne 0) {
        throw '安装 protoc-gen-go v1.36.11 失败。'
    }
} finally {
    $env:GOBIN = $previousGoBin
}
if (-not (Test-Path -LiteralPath $protocGenGo -PathType Leaf)) {
    throw "找不到 protoc-gen-go：$protocGenGo"
}
$protocGenGoVersion = (& $protocGenGo --version).Trim()
if ($LASTEXITCODE -ne 0 -or $protocGenGoVersion -ne $expectedProtocGenGoVersion) {
    throw "protoc-gen-go 版本异常，要求 $expectedProtocGenGoVersion，实际输出：$protocGenGoVersion"
}

[pscustomobject]@{
    GoVersion       = $expectedGoVersion
    TGFCTL          = $tgfctl
    TGFCTLVersion   = $tgfctlVersion
    Protoc          = $protoc
    ProtocVersion   = $protocVersion
    ProtocGenGo     = $protocGenGo
    ProtocGenGoVersion = $protocGenGoVersion
    ProtocArchiveURL = $protocArchiveURL
    ProtocArchiveSHA256 = $protocArchiveSHA256
}

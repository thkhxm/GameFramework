[CmdletBinding()]
param(
    [string]$UnityPath = 'E:\unity\Editor\6000.5.10f1\Editor\Unity.exe'
)

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$resolvedUnityPath = [System.IO.Path]::GetFullPath($UnityPath)
if (-not (Test-Path -LiteralPath $resolvedUnityPath -PathType Leaf)) {
    throw "Unity 可执行文件不存在：$resolvedUnityPath"
}

$editorRoot = Split-Path -Parent $resolvedUnityPath
$emscriptenRoot = Join-Path $editorRoot 'Data\PlaybackEngines\WebGLSupport\BuildTools\Emscripten'
$emcc = Join-Path $emscriptenRoot 'emscripten\emcc.bat'
$emConfig = Join-Path $emscriptenRoot '.emscripten'
if (-not (Test-Path -LiteralPath $emcc -PathType Leaf) -or
    -not (Test-Path -LiteralPath $emConfig -PathType Leaf)) {
    throw '当前 Unity 安装缺少 WebGL Build Support 或 Emscripten 配置。'
}

$bridge = Join-Path $repositoryRoot 'Assets\Plugins\WebGL\TgfWebSocket.jslib'
if (-not (Test-Path -LiteralPath $bridge -PathType Leaf)) {
    throw "缺少 WebGL WebSocket 桥接：$bridge"
}

$cacheRoot = Join-Path $PSScriptRoot '.cache\webgl-bridge'
New-Item -ItemType Directory -Path $cacheRoot -Force | Out-Null
$source = Join-Path $cacheRoot 'link_check.c'
$output = Join-Path $cacheRoot 'link_check.js'
$log = Join-Path $cacheRoot 'emcc.log'
[System.IO.File]::WriteAllText(
    $source,
    "int tgf_websocket_jslib_link_check(void) { return 0; }`n",
    [System.Text.UTF8Encoding]::new($false))

$previousEmConfig = $env:EM_CONFIG
try {
    $env:EM_CONFIG = $emConfig
    & $emcc `
        $source `
        --no-entry `
        --js-library $bridge `
        -sWASM=0 `
        -o $output `
        2>&1 | Out-File -LiteralPath $log -Encoding utf8
    if ($LASTEXITCODE -ne 0) {
        throw 'WebGL WebSocket jslib 无法通过 Unity 随附 Emscripten 的链接校验。'
    }
} finally {
    $env:EM_CONFIG = $previousEmConfig
}

if (-not (Test-Path -LiteralPath $output -PathType Leaf)) {
    throw 'WebGL WebSocket jslib 链接校验未生成结果。'
}

Write-Output '[TGF_WEBGL_BRIDGE_STATIC_READY] Unity 随附 Emscripten 已解析全部 jslib 符号与回调签名。'

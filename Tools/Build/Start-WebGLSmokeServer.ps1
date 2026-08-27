[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [string]$RootPath,

    [Parameter(Mandatory = $true)]
    [ValidateRange(1024, 65535)]
    [int]$Port,

    [switch]$InjectFrameworkSmokeArgument
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Write-HttpResponse {
    param(
        [Parameter(Mandatory = $true)]
        [System.Net.Sockets.NetworkStream]$Stream,

        [Parameter(Mandatory = $true)]
        [int]$StatusCode,

        [Parameter(Mandatory = $true)]
        [string]$Reason,

        [Parameter(Mandatory = $true)]
        [byte[]]$Body,

        [string]$ContentType = 'text/plain; charset=utf-8',

        [string]$ContentEncoding = '',

        [switch]$HeadersOnly
    )

    $headerLines = @(
        "HTTP/1.1 $StatusCode $Reason",
        "Content-Length: $($Body.Length)",
        "Content-Type: $ContentType",
        'Cache-Control: no-store',
        'Cross-Origin-Opener-Policy: same-origin',
        'Cross-Origin-Embedder-Policy: require-corp',
        'Cross-Origin-Resource-Policy: same-origin',
        'Connection: close')
    if (-not [string]::IsNullOrWhiteSpace($ContentEncoding)) {
        $headerLines += "Content-Encoding: $ContentEncoding"
    }

    $headerText = ($headerLines -join "`r`n") + "`r`n`r`n"
    $headerBytes = [Text.Encoding]::ASCII.GetBytes($headerText)
    $Stream.Write($headerBytes, 0, $headerBytes.Length)
    if (-not $HeadersOnly -and $Body.Length -gt 0) {
        $Stream.Write($Body, 0, $Body.Length)
    }

    $Stream.Flush()
}

function Get-ContentMetadata {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $contentEncoding = ''
    $contentPath = $Path
    if ($contentPath.EndsWith('.br', [StringComparison]::OrdinalIgnoreCase)) {
        $contentEncoding = 'br'
        $contentPath = $contentPath.Substring(0, $contentPath.Length - 3)
    }
    elseif ($contentPath.EndsWith('.gz', [StringComparison]::OrdinalIgnoreCase)) {
        $contentEncoding = 'gzip'
        $contentPath = $contentPath.Substring(0, $contentPath.Length - 3)
    }

    $contentType = switch ([IO.Path]::GetExtension($contentPath).ToLowerInvariant()) {
        '.html' { 'text/html; charset=utf-8' }
        '.js' { 'application/javascript; charset=utf-8' }
        '.json' { 'application/json; charset=utf-8' }
        '.css' { 'text/css; charset=utf-8' }
        '.wasm' { 'application/wasm' }
        '.data' { 'application/octet-stream' }
        '.symbols' { 'application/octet-stream' }
        '.png' { 'image/png' }
        '.jpg' { 'image/jpeg' }
        '.jpeg' { 'image/jpeg' }
        '.svg' { 'image/svg+xml' }
        '.ico' { 'image/x-icon' }
        default { 'application/octet-stream' }
    }

    return [PSCustomObject]@{
        ContentType = $contentType
        ContentEncoding = $contentEncoding
    }
}

function Write-HttpFileResponse {
    param(
        [Parameter(Mandatory = $true)]
        [System.Net.Sockets.NetworkStream]$Stream,

        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$ContentType,

        [string]$ContentEncoding = '',

        [switch]$HeadersOnly
    )

    $fileInfo = [IO.FileInfo]::new($Path)
    $headerLines = @(
        'HTTP/1.1 200 OK',
        "Content-Length: $($fileInfo.Length)",
        "Content-Type: $ContentType",
        'Cache-Control: no-store',
        'Cross-Origin-Opener-Policy: same-origin',
        'Cross-Origin-Embedder-Policy: require-corp',
        'Cross-Origin-Resource-Policy: same-origin',
        'Connection: close')
    if (-not [string]::IsNullOrWhiteSpace($ContentEncoding)) {
        $headerLines += "Content-Encoding: $ContentEncoding"
    }

    $headerText = ($headerLines -join "`r`n") + "`r`n`r`n"
    $headerBytes = [Text.Encoding]::ASCII.GetBytes($headerText)
    $Stream.Write($headerBytes, 0, $headerBytes.Length)
    if (-not $HeadersOnly) {
        $fileStream = [IO.File]::OpenRead($Path)
        try {
            $fileStream.CopyTo($Stream)
        }
        finally {
            $fileStream.Dispose()
        }
    }

    $Stream.Flush()
}

$resolvedRoot = (Resolve-Path -LiteralPath $RootPath).Path
$rootPrefix = $resolvedRoot.TrimEnd(
    [IO.Path]::DirectorySeparatorChar,
    [IO.Path]::AltDirectorySeparatorChar) + [IO.Path]::DirectorySeparatorChar
$pathComparison = if ([System.Runtime.InteropServices.RuntimeInformation]::IsOSPlatform(
        [System.Runtime.InteropServices.OSPlatform]::Windows)) {
    [StringComparison]::OrdinalIgnoreCase
}
else {
    [StringComparison]::Ordinal
}

$listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $Port)
$listener.Start()
Write-Output "[FRAMEWORK_WEBGL_HTTP_SERVER_READY] root=$resolvedRoot port=$Port"

try {
    while ($true) {
        $client = $listener.AcceptTcpClient()
        try {
            $stream = $client.GetStream()
            $reader = [IO.StreamReader]::new(
                $stream,
                [Text.Encoding]::ASCII,
                $false,
                4096,
                $true)
            try {
                $requestLine = $reader.ReadLine()
                while (-not [string]::IsNullOrEmpty($reader.ReadLine())) {
                    # 丢弃请求头；本地冒烟服务器不接受请求体。
                }
            }
            finally {
                $reader.Dispose()
            }

            $match = [Regex]::Match($requestLine, '^(?<method>GET|HEAD)\s+(?<target>\S+)\s+HTTP/1\.[01]$')
            if (-not $match.Success) {
                $body = [Text.Encoding]::UTF8.GetBytes('仅支持 GET 或 HEAD。')
                Write-HttpResponse -Stream $stream -StatusCode 405 -Reason 'Method Not Allowed' -Body $body
                continue
            }

            $method = $match.Groups['method'].Value
            $requestUri = [Uri]::new("http://127.0.0.1:$Port$($match.Groups['target'].Value)")
            $relativePath = [Uri]::UnescapeDataString($requestUri.AbsolutePath).TrimStart('/')
            if ([string]::IsNullOrWhiteSpace($relativePath)) {
                $relativePath = 'index.html'
            }

            $relativePath = $relativePath.Replace('/', [IO.Path]::DirectorySeparatorChar)
            $candidatePath = [IO.Path]::GetFullPath((Join-Path $resolvedRoot $relativePath))
            if (-not $candidatePath.StartsWith($rootPrefix, $pathComparison)) {
                $body = [Text.Encoding]::UTF8.GetBytes('拒绝访问构建目录之外的路径。')
                Write-HttpResponse -Stream $stream -StatusCode 403 -Reason 'Forbidden' -Body $body
                continue
            }

            if (Test-Path -LiteralPath $candidatePath -PathType Container) {
                $candidatePath = Join-Path $candidatePath 'index.html'
            }

            if (-not (Test-Path -LiteralPath $candidatePath -PathType Leaf)) {
                $body = [Text.Encoding]::UTF8.GetBytes('文件不存在。')
                Write-HttpResponse -Stream $stream -StatusCode 404 -Reason 'Not Found' -Body $body
                continue
            }

            $metadata = Get-ContentMetadata -Path $candidatePath
            if ($InjectFrameworkSmokeArgument -and
                [string]::Equals(
                    $candidatePath,
                    (Join-Path $resolvedRoot 'index.html'),
                    $pathComparison)) {
                $indexText = [IO.File]::ReadAllText($candidatePath, [Text.Encoding]::UTF8)
                $argumentPattern = [Regex]::new(
                    '(?<prefix>arguments\s*:\s*)\[(?<items>[^\]]*)\]',
                    [Text.RegularExpressions.RegexOptions]::CultureInvariant)
                if (-not $argumentPattern.IsMatch($indexText)) {
                    $body = [Text.Encoding]::UTF8.GetBytes(
                        'WebGL index.html 缺少 Unity 6.5 config.arguments，无法注入完整冒烟参数。')
                    Write-HttpResponse `
                        -Stream $stream `
                        -StatusCode 500 `
                        -Reason 'Smoke Argument Missing' `
                        -Body $body
                    continue
                }

                $replaceArgument = [Text.RegularExpressions.MatchEvaluator]{
                    param([Text.RegularExpressions.Match]$argumentMatch)

                    $items = $argumentMatch.Groups['items'].Value.Trim()
                    if ($items -match '[''"]-framework-smoke[''"]') {
                        return $argumentMatch.Value
                    }

                    $newItems = if ([string]::IsNullOrWhiteSpace($items)) {
                        '"-framework-smoke"'
                    }
                    else {
                        '"-framework-smoke", ' + $items
                    }

                    return $argumentMatch.Groups['prefix'].Value + '[' + $newItems + ']'
                }
                $indexText = $argumentPattern.Replace($indexText, $replaceArgument)
                $bodyBytes = [Text.Encoding]::UTF8.GetBytes($indexText)
                Write-HttpResponse `
                    -Stream $stream `
                    -StatusCode 200 `
                    -Reason 'OK' `
                    -Body $bodyBytes `
                    -ContentType $metadata.ContentType `
                    -ContentEncoding $metadata.ContentEncoding `
                    -HeadersOnly:($method -eq 'HEAD')
            }
            else {
                Write-HttpFileResponse `
                    -Stream $stream `
                    -Path $candidatePath `
                    -ContentType $metadata.ContentType `
                    -ContentEncoding $metadata.ContentEncoding `
                    -HeadersOnly:($method -eq 'HEAD')
            }
        }
        catch {
            Write-Error "处理本地 HTTP 请求失败：$($_.Exception.Message)" -ErrorAction Continue
        }
        finally {
            $client.Dispose()
        }
    }
}
finally {
    $listener.Stop()
}

[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'

$repositoryRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$serverRoot = Join-Path $repositoryRoot 'Server\TGFReference'
$outputRoot = Join-Path $PSScriptRoot '.cache\smoke'
$serverExecutable = Join-Path $outputRoot 'framework-server.exe'
$smokeExecutable = Join-Path $outputRoot 'protocol-smoke.exe'
$standardOutput = Join-Path $outputRoot 'server.stdout.log'
$standardError = Join-Path $outputRoot 'server.stderr.log'

New-Item -ItemType Directory -Path $outputRoot -Force | Out-Null

Push-Location $serverRoot
try {
    & go build -o $serverExecutable .
    if ($LASTEXITCODE -ne 0) {
        throw "构建参考服务器失败，退出码 $LASTEXITCODE"
    }
    & go build -o $smokeExecutable ./cmd/protocol-smoke
    if ($LASTEXITCODE -ne 0) {
        throw "构建协议冒烟客户端失败，退出码 $LASTEXITCODE"
    }
} finally {
    Pop-Location
}

$serverProcess = $null
try {
    $serverProcess = Start-Process `
        -FilePath $serverExecutable `
        -WorkingDirectory $serverRoot `
        -PassThru `
        -WindowStyle Hidden `
        -RedirectStandardOutput $standardOutput `
        -RedirectStandardError $standardError

    $ready = $false
    $deadline = [DateTime]::UtcNow.AddSeconds(15)
    while ([DateTime]::UtcNow -lt $deadline) {
        if ($serverProcess.HasExited) {
            throw "参考服务器在端口就绪前退出，退出码 $($serverProcess.ExitCode)"
        }
        $client = [System.Net.Sockets.TcpClient]::new()
        try {
            $connectTask = $client.ConnectAsync('127.0.0.1', 8082)
            if ($connectTask.Wait(250) -and $client.Connected) {
                $ready = $true
                break
            }
        } catch {
            # 端口尚未就绪时继续有界重试。
        } finally {
            $client.Dispose()
        }
        Start-Sleep -Milliseconds 100
    }
    if (-not $ready) {
        throw '参考服务器 WebSocket 端口在 15 秒内未就绪。'
    }

    Push-Location $serverRoot
    try {
        & $smokeExecutable
        if ($LASTEXITCODE -ne 0) {
            throw "协议冒烟客户端失败，退出码 $LASTEXITCODE"
        }
    } finally {
        Pop-Location
    }
} catch {
    if (Test-Path -LiteralPath $standardError -PathType Leaf) {
        Write-Error ((Get-Content -LiteralPath $standardError -Tail 40) -join [Environment]::NewLine) -ErrorAction Continue
    }
    throw
} finally {
    if ($serverProcess -and -not $serverProcess.HasExited) {
        Stop-Process -Id $serverProcess.Id -Force
        $serverProcess.WaitForExit()
    }
}

Write-Output '[TGF_PROTOCOL_PROCESS_SMOKE_READY]'

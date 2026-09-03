Set-StrictMode -Version Latest

function Protect-UnityEvidenceLog {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [string]$AllowedRoot
    )

    $resolvedRoot = [IO.Path]::GetFullPath($AllowedRoot).TrimEnd(
        [IO.Path]::DirectorySeparatorChar,
        [IO.Path]::AltDirectorySeparatorChar)
    $resolvedPath = [IO.Path]::GetFullPath($Path)
    $rootPrefix = $resolvedRoot + [IO.Path]::DirectorySeparatorChar
    if (-not $resolvedPath.StartsWith(
            $rootPrefix,
            [StringComparison]::OrdinalIgnoreCase)) {
        throw "Unity 证据日志越出允许目录，拒绝脱敏：$resolvedPath。"
    }

    if (-not (Test-Path -LiteralPath $resolvedPath -PathType Leaf)) {
        return
    }

    $content = [IO.File]::ReadAllText($resolvedPath, [Text.Encoding]::UTF8)
    $rules = @(
        @{
            Pattern = '(?i)(?<prefix>-(?:accessToken|password|serial)(?:=|[ \t\r\n]+))(?<secret>(?:"[^"\r\n]*")|(?:''[^''\r\n]*'')|(?:[^\s\r\n]+))'
            Replacement = '${prefix}[REDACTED]'
        },
        @{
            Pattern = '(?i)(?<prefix>"(?:accessToken|password|serial)"\s*:\s*")(?<secret>[^"\r\n]*)(?<suffix>")'
            Replacement = '${prefix}[REDACTED]${suffix}'
        },
        @{
            Pattern = '(?i)(?<prefix>Authorization\s*[:=]\s*Bearer\s+)(?<secret>[A-Za-z0-9._~+/=-]+)'
            Replacement = '${prefix}[REDACTED]'
        },
        @{
            Pattern = '(?im)(?<prefix>\b(?:UNITY_ACCESS_TOKEN|UNITY_PASSWORD|UNITY_SERIAL)\s*=\s*)(?<secret>[^\s\r\n]+)'
            Replacement = '${prefix}[REDACTED]'
        }
    )

    $redacted = $content
    foreach ($rule in $rules) {
        $redacted = [Text.RegularExpressions.Regex]::Replace(
            $redacted,
            [string]$rule.Pattern,
            [string]$rule.Replacement)
    }

    if ($redacted -ceq $content) {
        return
    }

    $directory = [IO.Path]::GetDirectoryName($resolvedPath)
    $temporaryPath = Join-Path `
        $directory `
        ('.unity-log-redaction-' + [Guid]::NewGuid().ToString('N') + '.tmp')
    try {
        [IO.File]::WriteAllText(
            $temporaryPath,
            $redacted,
            [Text.UTF8Encoding]::new($false))
        [IO.File]::Move($temporaryPath, $resolvedPath, $true)
    }
    finally {
        if (Test-Path -LiteralPath $temporaryPath -PathType Leaf) {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }

    $verified = [IO.File]::ReadAllText($resolvedPath, [Text.Encoding]::UTF8)
    foreach ($rule in $rules) {
        $secondPass = [Text.RegularExpressions.Regex]::Replace(
            $verified,
            [string]$rule.Pattern,
            [string]$rule.Replacement)
        if ($secondPass -cne $verified) {
            throw "Unity 证据日志脱敏复验失败：$resolvedPath。"
        }
    }
}

Export-ModuleMember -Function Protect-UnityEvidenceLog

[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$modulePath = Join-Path $PSScriptRoot 'UnityEvidenceSecurity.psm1'
Import-Module $modulePath -Force

$temporaryBase = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\') + '\'
$temporaryRoot = Join-Path `
    $temporaryBase `
    ('tgf-unity-evidence-security-' + [Guid]::NewGuid().ToString('N'))
[IO.Directory]::CreateDirectory($temporaryRoot) | Out-Null
try {
    $fixturePath = Join-Path $temporaryRoot 'unity.log'
    $fixture = @'
命令行：-accessToken test-access-value -serial "test-serial-value"
-password
test-password-value
Authorization: Bearer test.bearer/value==
{"accessToken":"test-json-value","message":"保留正文"}
UNITY_ACCESS_TOKEN=test-environment-value
'@
    [IO.File]::WriteAllText(
        $fixturePath,
        $fixture,
        [Text.UTF8Encoding]::new($false))

    Protect-UnityEvidenceLog -Path $fixturePath -AllowedRoot $temporaryRoot
    Protect-UnityEvidenceLog -Path $fixturePath -AllowedRoot $temporaryRoot
    $redacted = [IO.File]::ReadAllText($fixturePath, [Text.Encoding]::UTF8)
    foreach ($forbidden in @(
            'test-access-value',
            'test-serial-value',
            'test-password-value',
            'test.bearer/value==',
            'test-json-value',
            'test-environment-value')) {
        if ($redacted.Contains($forbidden, [StringComparison]::Ordinal)) {
            throw 'Unity 证据日志仍包含测试敏感值。'
        }
    }
    if (-not $redacted.Contains('保留正文', [StringComparison]::Ordinal) `
        -or ([regex]::Matches($redacted, '\[REDACTED\]')).Count -ne 6) {
        throw 'Unity 证据日志脱敏结果不完整或破坏了普通正文。'
    }

    $outsidePath = [IO.Path]::GetFullPath(
        (Join-Path $temporaryRoot '..\outside-unity.log'))
    try {
        Protect-UnityEvidenceLog -Path $outsidePath -AllowedRoot $temporaryRoot
        throw 'Unity 证据日志路径越界未被拒绝。'
    }
    catch {
        if ($_.Exception.Message -eq 'Unity 证据日志路径越界未被拒绝。') {
            throw
        }
    }

    $repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
    $integrations = @{
        'Tools/Build/Invoke-FrameworkBuild.ps1' = 4
        'Tools/CI/Invoke-FrameworkCI.ps1' = 1
        'Tools/HybridCLR/Invoke-GenerateAll.ps1' = 1
        'Tools/YooAsset/Invoke-BuildPackages.ps1' = 1
        'Tools/DOTween/Invoke-DOTweenProProvisioning.ps1' = 2
    }
    foreach ($entry in $integrations.GetEnumerator()) {
        $integrationPath = Join-Path `
            $repositoryRoot `
            $entry.Key.Replace('/', [IO.Path]::DirectorySeparatorChar)
        $integrationText = [IO.File]::ReadAllText(
            $integrationPath,
            [Text.Encoding]::UTF8)
        if (-not $integrationText.Contains(
                'UnityEvidenceSecurity.psm1',
                [StringComparison]::Ordinal) `
            -or ([regex]::Matches(
                    $integrationText,
                    'Protect-UnityEvidenceLog')).Count -lt [int]$entry.Value) {
            throw "Unity 证据日志脱敏未覆盖受控入口：$($entry.Key)。"
        }
    }

    Write-Output '[UNITY_EVIDENCE_SECURITY_READY] Unity 命令行敏感参数脱敏与路径门禁通过。'
}
finally {
    $resolvedTemporaryRoot = [IO.Path]::GetFullPath($temporaryRoot)
    if ($resolvedTemporaryRoot.StartsWith(
            $temporaryBase,
            [StringComparison]::OrdinalIgnoreCase) `
        -and (Test-Path -LiteralPath $resolvedTemporaryRoot -PathType Container)) {
        [IO.Directory]::Delete($resolvedTemporaryRoot, $true)
    }
}

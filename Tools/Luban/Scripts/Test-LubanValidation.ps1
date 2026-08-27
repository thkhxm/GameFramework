[CmdletBinding()]
param()

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$lubanRoot = [System.IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$verificationRoot = Join-Path $lubanRoot 'ValidationWorkspace'
$invalidCaseRoot = Join-Path $verificationRoot 'invalid-foreign-key'
$verificationRootPath = [System.IO.Path]::GetFullPath($verificationRoot).TrimEnd([System.IO.Path]::DirectorySeparatorChar) + [System.IO.Path]::DirectorySeparatorChar
$invalidCasePath = [System.IO.Path]::GetFullPath($invalidCaseRoot)
if (-not $invalidCasePath.StartsWith($verificationRootPath, [System.StringComparison]::OrdinalIgnoreCase)) {
    throw "拒绝操作验证目录之外的路径：$invalidCasePath"
}

if (Test-Path -LiteralPath $invalidCasePath) {
    Remove-Item -LiteralPath $invalidCasePath -Recurse -Force
}
New-Item -ItemType Directory -Path $invalidCasePath | Out-Null
Copy-Item -LiteralPath (Join-Path $lubanRoot 'Config') -Destination $invalidCasePath -Recurse
Copy-Item -LiteralPath (Join-Path $lubanRoot 'Schema') -Destination $invalidCasePath -Recurse
Copy-Item -LiteralPath (Join-Path $lubanRoot 'Data') -Destination $invalidCasePath -Recurse

$invalidDataPath = Join-Path $invalidCasePath 'Data/starter_loadout.json'
$invalidData = Get-Content -LiteralPath $invalidDataPath -Raw | ConvertFrom-Json
$invalidData.starterItemId = 999999
$invalidData.starterItemCount = 0
[System.IO.File]::WriteAllText(
    $invalidDataPath,
    (($invalidData | ConvertTo-Json -Depth 4) + "`n"),
    [System.Text.UTF8Encoding]::new($false))

& (Join-Path $PSScriptRoot 'Get-Luban.ps1')

$toolchain = @{}
foreach ($line in Get-Content -LiteralPath (Join-Path $lubanRoot 'Config/toolchain.env')) {
    $trimmed = $line.Trim()
    if ($trimmed.Length -eq 0 -or $trimmed.StartsWith('#')) {
        continue
    }
    $parts = $trimmed.Split(@('='), 2)
    $toolchain[$parts[0]] = $parts[1]
}

$outputCodeDirectory = Join-Path $invalidCasePath 'Output/Code'
$outputDataDirectory = Join-Path $invalidCasePath 'Output/Data'
New-Item -ItemType Directory -Path $outputCodeDirectory -Force | Out-Null
New-Item -ItemType Directory -Path $outputDataDirectory -Force | Out-Null

$arguments = @(
    (Join-Path $lubanRoot ".runtime/v$($toolchain.LUBAN_VERSION)/Luban/Luban.dll"),
    '-t', 'client',
    '-c', 'cs-bin',
    '-d', 'bin',
    '--conf', (Join-Path $invalidCasePath 'Config/luban.conf'),
    '--validationFailAsError',
    '-x', "outputCodeDir=$outputCodeDirectory",
    '-x', "outputDataDir=$outputDataDirectory"
)

$originalRollForward = $env:DOTNET_ROLL_FORWARD
try {
    if ([string]::IsNullOrWhiteSpace($originalRollForward)) {
        $env:DOTNET_ROLL_FORWARD = 'Major'
    }
    & dotnet @arguments
    $validationExitCode = $LASTEXITCODE
}
finally {
    if ($null -eq $originalRollForward) {
        Remove-Item Env:DOTNET_ROLL_FORWARD -ErrorAction SilentlyContinue
    }
    else {
        $env:DOTNET_ROLL_FORWARD = $originalRollForward
    }
}

if ($validationExitCode -eq 0) {
    throw '无效外键和越界数值未触发 Luban 校验失败。'
}

Write-Host "Luban 无效数据校验验证通过，生成器按预期返回非零退出码：$validationExitCode"

# 负向用例的非零码是预期结果，避免污染调用方后续门禁判断。
$global:LASTEXITCODE = 0

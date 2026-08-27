[CmdletBinding()]
param(
    [string]$ProjectPath = (Join-Path $PSScriptRoot '..\..'),

    [string]$PlayerPath = '',

    [ValidateRange(10, 3600)]
    [int]$TimeoutSeconds = 900
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$script:BlockedMarker = '[FRAMEWORK_WINDOWS_AUTHENTICODE_BLOCKED]'

function Stop-AuthenticodeBlocked {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    throw "$script:BlockedMarker $Message"
}

function Assert-RequiredEnvironment {
    $requiredNames = @(
        'TGF_WINDOWS_SIGN_HOOK_PATH',
        'TGF_WINDOWS_CERTIFICATE_SHA256',
        'TGF_WINDOWS_TIMESTAMP_URL'
    )
    $missingNames = @($requiredNames | Where-Object {
            [string]::IsNullOrWhiteSpace([Environment]::GetEnvironmentVariable(
                    $_,
                    [EnvironmentVariableTarget]::Process))
        })
    if ($missingNames.Count -gt 0) {
        Stop-AuthenticodeBlocked `
            -Message "缺少 Windows 发布签名必需材料：$($missingNames -join '、')。"
    }
}

function Assert-PathInsideRoot {
    param(
        [Parameter(Mandatory = $true)]
        [string]$CandidatePath,

        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $resolvedCandidate = [IO.Path]::GetFullPath($CandidatePath)
    $resolvedRoot = [IO.Path]::GetFullPath($RootPath).TrimEnd(
        [IO.Path]::DirectorySeparatorChar,
        [IO.Path]::AltDirectorySeparatorChar)
    $rootPrefix = $resolvedRoot + [IO.Path]::DirectorySeparatorChar
    if (-not $resolvedCandidate.StartsWith(
            $rootPrefix,
            [StringComparison]::OrdinalIgnoreCase)) {
        Stop-AuthenticodeBlocked -Message "$Description 越出允许目录：$resolvedRoot。"
    }

    return $resolvedCandidate
}

function Get-CertificateSha256 {
    param(
        [Parameter(Mandatory = $true)]
        [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate
    )

    if ($null -eq $Certificate.RawData -or $Certificate.RawData.Length -le 0) {
        Stop-AuthenticodeBlocked -Message '签名证书没有可验证的原始数据。'
    }

    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return [Convert]::ToHexString(
            $sha256.ComputeHash($Certificate.RawData)).ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
}

function Get-ExpectedCertificateSha256 {
    $configuredFingerprint = $env:TGF_WINDOWS_CERTIFICATE_SHA256
    if ($configuredFingerprint -notmatch '^[0-9a-fA-F:\s]+$') {
        Stop-AuthenticodeBlocked `
            -Message 'TGF_WINDOWS_CERTIFICATE_SHA256 只能包含十六进制、冒号和空白分隔符。'
    }

    $normalizedFingerprint = $configuredFingerprint -replace '[:\s]', ''
    if ($normalizedFingerprint -notmatch '^[0-9a-fA-F]{64}$') {
        Stop-AuthenticodeBlocked `
            -Message 'TGF_WINDOWS_CERTIFICATE_SHA256 必须是六十四位 SHA-256 指纹。'
    }

    return $normalizedFingerprint.ToLowerInvariant()
}

function Get-TimestampUri {
    $timestampUri = $null
    if (-not [Uri]::TryCreate(
            $env:TGF_WINDOWS_TIMESTAMP_URL,
            [UriKind]::Absolute,
            [ref]$timestampUri) -or
        -not [string]::Equals(
            $timestampUri.Scheme,
            [Uri]::UriSchemeHttps,
            [StringComparison]::OrdinalIgnoreCase) -or
        [string]::IsNullOrWhiteSpace($timestampUri.Host) -or
        -not [string]::IsNullOrWhiteSpace($timestampUri.UserInfo) -or
        -not [string]::IsNullOrWhiteSpace($timestampUri.Query) -or
        -not [string]::IsNullOrWhiteSpace($timestampUri.Fragment)) {
        Stop-AuthenticodeBlocked `
            -Message 'TGF_WINDOWS_TIMESTAMP_URL 必须是无用户信息、无查询、无片段的绝对 HTTPS 地址。'
    }

    return $timestampUri
}

function Get-RequiredManifestValue {
    param(
        [Parameter(Mandatory = $true)]
        [object]$Manifest,

        [Parameter(Mandatory = $true)]
        [string]$Name
    )

    if ($Manifest.PSObject.Properties.Name -notcontains $Name -or
        [string]::IsNullOrWhiteSpace([string]$Manifest.$Name)) {
        Stop-AuthenticodeBlocked -Message "内嵌 BuildManifest 缺少 $Name。"
    }

    return [string]$Manifest.$Name
}

function Get-PlayerLayout {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ResolvedProjectPath,

        [Parameter(Mandatory = $true)]
        [string]$ConfiguredPlayerPath
    )

    $releaseRoot = [IO.Path]::GetFullPath(
        (Join-Path $ResolvedProjectPath 'Builds\Release\Windows'))
    $candidatePlayer = if ([IO.Path]::IsPathRooted($ConfiguredPlayerPath)) {
        $ConfiguredPlayerPath
    }
    else {
        Join-Path $ResolvedProjectPath $ConfiguredPlayerPath
    }
    $candidatePlayer = Assert-PathInsideRoot `
        -CandidatePath $candidatePlayer `
        -RootPath $releaseRoot `
        -Description 'Windows 发布 Player'
    if (-not (Test-Path -LiteralPath $candidatePlayer -PathType Leaf)) {
        Stop-AuthenticodeBlocked -Message "Windows 发布 Player 不存在：$candidatePlayer。"
    }

    $resolvedPlayer = (Resolve-Path -LiteralPath $candidatePlayer).Path
    if (-not $resolvedPlayer.EndsWith('.exe', [StringComparison]::OrdinalIgnoreCase)) {
        Stop-AuthenticodeBlocked -Message "Windows 发布签名目标必须是 exe：$resolvedPlayer。"
    }

    $playerInfo = Get-Item -LiteralPath $resolvedPlayer
    if ($playerInfo.Length -le 0) {
        Stop-AuthenticodeBlocked -Message "Windows 发布 Player 为空：$resolvedPlayer。"
    }
    if (($playerInfo.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        Stop-AuthenticodeBlocked -Message 'Windows 发布 Player 不得是重解析点。'
    }

    $playerDirectory = $playerInfo.DirectoryName
    $playerName = [IO.Path]::GetFileNameWithoutExtension($resolvedPlayer)
    $dataDirectory = Join-Path $playerDirectory "${playerName}_Data"
    if (-not (Test-Path -LiteralPath $dataDirectory -PathType Container)) {
        Stop-AuthenticodeBlocked -Message "Windows 发布 Player 缺少同名 Data 目录：$dataDirectory。"
    }

    $dataDirectories = @(Get-ChildItem -LiteralPath $playerDirectory -Directory |
        Where-Object { $_.Name.EndsWith('_Data', [StringComparison]::OrdinalIgnoreCase) })
    if ($dataDirectories.Count -ne 1 -or
        -not [string]::Equals(
            $dataDirectories[0].FullName,
            (Resolve-Path -LiteralPath $dataDirectory).Path,
            [StringComparison]::OrdinalIgnoreCase)) {
        Stop-AuthenticodeBlocked `
            -Message "Windows 发布目录必须只包含一个与 Player 同名的 Data 目录，实际数量为 $($dataDirectories.Count)。"
    }

    $requiredFiles = @(
        (Join-Path $playerDirectory 'UnityPlayer.dll'),
        (Join-Path $playerDirectory 'GameAssembly.dll'),
        (Join-Path $dataDirectory 'app.info'),
        (Join-Path $dataDirectory 'boot.config'),
        (Join-Path $dataDirectory 'globalgamemanagers'),
        (Join-Path $dataDirectory 'globalgamemanagers.assets'),
        (Join-Path $dataDirectory 'ScriptingAssemblies.json'),
        (Join-Path $dataDirectory 'il2cpp_data\Metadata\global-metadata.dat'),
        (Join-Path $dataDirectory 'StreamingAssets\tgf\BuildManifest.json')
    )
    foreach ($requiredFile in $requiredFiles) {
        if (-not (Test-Path -LiteralPath $requiredFile -PathType Leaf) -or
            (Get-Item -LiteralPath $requiredFile).Length -le 0) {
            Stop-AuthenticodeBlocked `
                -Message "Windows 发布 Player/Data 布局缺少非空文件：$requiredFile。"
        }
    }

    $layoutItems = @(Get-ChildItem -LiteralPath $playerDirectory -Recurse -Force)
    $reparseItems = @($layoutItems | Where-Object {
            ($_.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0
        })
    if ($reparseItems.Count -gt 0) {
        Stop-AuthenticodeBlocked `
            -Message "Windows 发布 Player/Data 不得包含重解析点：$($reparseItems[0].FullName)。"
    }

    $immutableFiles = @($layoutItems |
        Where-Object {
            $_ -is [IO.FileInfo] -and
            -not [string]::Equals(
                $_.FullName,
                $resolvedPlayer,
                [StringComparison]::OrdinalIgnoreCase)
        } |
        Sort-Object FullName |
        ForEach-Object {
            [pscustomobject]@{
                RelativePath = $_.FullName.Substring($playerDirectory.Length).
                    TrimStart('\').Replace('\', '/')
                Bytes = [long]$_.Length
                Sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).
                    Hash.ToLowerInvariant()
            }
        })
    if ($immutableFiles.Count -lt $requiredFiles.Count) {
        Stop-AuthenticodeBlocked -Message 'Windows 发布 Player/Data 的不可变文件集合不完整。'
    }

    $manifestPath = Join-Path $dataDirectory 'StreamingAssets\tgf\BuildManifest.json'
    try {
        $manifest = Get-Content -LiteralPath $manifestPath -Raw |
            ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        Stop-AuthenticodeBlocked `
            -Message "Windows 发布 Player 内嵌 BuildManifest 无法解析：$manifestPath。"
    }

    $profileId = Get-RequiredManifestValue -Manifest $manifest -Name 'profileId'
    $target = Get-RequiredManifestValue -Manifest $manifest -Name 'target'
    $serverEnvironment = Get-RequiredManifestValue `
        -Manifest $manifest `
        -Name 'serverEnvironment'
    $sourceRevision = Get-RequiredManifestValue -Manifest $manifest -Name 'sourceRevision'
    $buildNumber = Get-RequiredManifestValue -Manifest $manifest -Name 'buildNumber'
    if ($profileId -cne 'release-windows' -or
        $target -cne 'Windows64' -or
        $serverEnvironment -cne 'Production') {
        Stop-AuthenticodeBlocked `
            -Message '内嵌 BuildManifest 必须是 release-windows/Windows64/Production 身份。'
    }
    if ($sourceRevision -notmatch '^[0-9a-f]{40}$') {
        Stop-AuthenticodeBlocked -Message '内嵌 sourceRevision 必须是四十位小写 Git 修订号。'
    }
    if ($buildNumber.Length -gt 128 -or $buildNumber -notmatch '^[A-Za-z0-9._-]+$') {
        Stop-AuthenticodeBlocked -Message '内嵌 buildNumber 格式无效。'
    }

    $gitRevisionOutput = @(& git -C $ResolvedProjectPath rev-parse HEAD 2>&1 |
        ForEach-Object { $_.ToString() })
    if ($LASTEXITCODE -ne 0 -or $gitRevisionOutput.Count -ne 1 -or
        $gitRevisionOutput[0] -notmatch '^[0-9a-f]{40}$') {
        Stop-AuthenticodeBlocked -Message '无法取得当前 Git HEAD，拒绝签名未绑定来源的 Player。'
    }
    if ($sourceRevision -cne $gitRevisionOutput[0]) {
        Stop-AuthenticodeBlocked -Message '内嵌 sourceRevision 与当前 Git HEAD 不一致。'
    }
    if (-not [string]::IsNullOrWhiteSpace($env:TGF_SOURCE_REVISION) -and
        $sourceRevision -cne $env:TGF_SOURCE_REVISION) {
        Stop-AuthenticodeBlocked -Message '内嵌 sourceRevision 与 TGF_SOURCE_REVISION 不一致。'
    }
    if (-not [string]::IsNullOrWhiteSpace($env:TGF_BUILD_NUMBER) -and
        $buildNumber -cne $env:TGF_BUILD_NUMBER) {
        Stop-AuthenticodeBlocked -Message '内嵌 buildNumber 与 TGF_BUILD_NUMBER 不一致。'
    }

    return [pscustomobject]@{
        PlayerPath = $resolvedPlayer
        DataDirectory = (Resolve-Path -LiteralPath $dataDirectory).Path
        ManifestPath = $manifestPath
        ManifestSha256 = (Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash.ToLowerInvariant()
        ProfileId = $profileId
        SourceRevision = $sourceRevision
        BuildNumber = $buildNumber
        ImmutableFiles = $immutableFiles
    }
}

function Assert-ImmutablePlayerLayout {
    param(
        [Parameter(Mandatory = $true)]
        [object[]]$BeforeFiles,

        [Parameter(Mandatory = $true)]
        [object[]]$AfterFiles
    )

    if ($BeforeFiles.Count -ne $AfterFiles.Count) {
        Stop-AuthenticodeBlocked `
            -Message "签名钩子改变了 Player/Data 非 EXE 文件数量：$($BeforeFiles.Count)/$($AfterFiles.Count)。"
    }

    $afterByPath = @{}
    foreach ($file in $AfterFiles) {
        $key = ([string]$file.RelativePath).ToLowerInvariant()
        if ($afterByPath.ContainsKey($key)) {
            Stop-AuthenticodeBlocked -Message "签名后 Player/Data 文件路径重复：$($file.RelativePath)。"
        }

        $afterByPath[$key] = $file
    }

    foreach ($beforeFile in $BeforeFiles) {
        $key = ([string]$beforeFile.RelativePath).ToLowerInvariant()
        if (-not $afterByPath.ContainsKey($key)) {
            Stop-AuthenticodeBlocked `
                -Message "签名钩子删除了 Player/Data 文件：$($beforeFile.RelativePath)。"
        }

        $afterFile = $afterByPath[$key]
        if ([string]$beforeFile.RelativePath -cne [string]$afterFile.RelativePath -or
            [long]$beforeFile.Bytes -ne [long]$afterFile.Bytes -or
            [string]$beforeFile.Sha256 -cne [string]$afterFile.Sha256) {
            Stop-AuthenticodeBlocked `
                -Message "签名钩子改写了 Player/Data 非 EXE 文件：$($beforeFile.RelativePath)。"
        }
    }
}

function Get-ImmutablePlayerLayoutSha256 {
    param(
        [Parameter(Mandatory = $true)]
        [object[]]$Files
    )

    $canonicalText = ($Files | Sort-Object RelativePath | ForEach-Object {
            "$($_.RelativePath)`0$($_.Bytes)`0$($_.Sha256)"
        }) -join "`n"
    $bytes = [Text.UTF8Encoding]::new($false).GetBytes($canonicalText)
    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return [Convert]::ToHexString($sha256.ComputeHash($bytes)).ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
}

function Get-SigningHookPath {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ResolvedProjectPath
    )

    $configuredHook = $env:TGF_WINDOWS_SIGN_HOOK_PATH
    if (-not [IO.Path]::IsPathRooted($configuredHook)) {
        Stop-AuthenticodeBlocked -Message 'TGF_WINDOWS_SIGN_HOOK_PATH 必须是 Runner 受控的绝对路径。'
    }
    $candidateHook = $configuredHook
    if (-not (Test-Path -LiteralPath $candidateHook -PathType Leaf)) {
        Stop-AuthenticodeBlocked `
            -Message "TGF_WINDOWS_SIGN_HOOK_PATH 指向的签名钩子不存在：$candidateHook。"
    }

    $resolvedHook = (Resolve-Path -LiteralPath $candidateHook).Path
    $hookInfo = Get-Item -LiteralPath $resolvedHook
    $projectPrefix = $ResolvedProjectPath.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if ($resolvedHook.StartsWith($projectPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        Stop-AuthenticodeBlocked -Message 'Windows 发布签名钩子必须位于仓库之外的 Runner 受控目录。'
    }
    if ($hookInfo.Length -le 0) {
        Stop-AuthenticodeBlocked -Message 'Windows 发布签名钩子为空。'
    }
    if (($hookInfo.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) {
        Stop-AuthenticodeBlocked -Message 'Windows 发布签名钩子不得是重解析点。'
    }

    $allowedExtensions = @('.ps1', '.exe', '.cmd', '.bat', '.com')
    if ($allowedExtensions -notcontains [IO.Path]::GetExtension($resolvedHook).ToLowerInvariant()) {
        Stop-AuthenticodeBlocked `
            -Message 'Windows 发布签名钩子只允许 ps1、exe、cmd、bat 或 com。'
    }

    return $resolvedHook
}

function Invoke-SigningHook {
    param(
        [Parameter(Mandatory = $true)]
        [string]$HookPath,

        [Parameter(Mandatory = $true)]
        [string]$UnsignedPlayerPath,

        [Parameter(Mandatory = $true)]
        [int]$Timeout
    )

    $pwshCommand = Get-Command `
        -Name 'pwsh' `
        -CommandType Application `
        -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $pwshCommand) {
        Stop-AuthenticodeBlocked -Message '未找到 pwsh，无法隔离执行 Windows 发布签名钩子。'
    }

    $previousHookPath = [Environment]::GetEnvironmentVariable(
        'TGF_WINDOWS_SIGN_HOOK_PATH',
        [EnvironmentVariableTarget]::Process)
    $previousPlayerPath = [Environment]::GetEnvironmentVariable(
        'TGF_WINDOWS_UNSIGNED_PLAYER_PATH',
        [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable(
        'TGF_WINDOWS_SIGN_HOOK_PATH',
        $HookPath,
        [EnvironmentVariableTarget]::Process)
    [Environment]::SetEnvironmentVariable(
        'TGF_WINDOWS_UNSIGNED_PLAYER_PATH',
        $UnsignedPlayerPath,
        [EnvironmentVariableTarget]::Process)

    $process = $null
    try {
        $processStartInfo = [Diagnostics.ProcessStartInfo]::new()
        $processStartInfo.FileName = $pwshCommand.Source
        $processStartInfo.UseShellExecute = $false
        $processStartInfo.CreateNoWindow = $true
        $processStartInfo.ArgumentList.Add('-NoLogo')
        $processStartInfo.ArgumentList.Add('-NoProfile')
        $processStartInfo.ArgumentList.Add('-NonInteractive')
        $processStartInfo.ArgumentList.Add('-Command')
        $processStartInfo.ArgumentList.Add(
            '$ErrorActionPreference = ''Stop''; ' +
            '$global:LASTEXITCODE = 0; ' +
            'try { ' +
            '& $env:TGF_WINDOWS_SIGN_HOOK_PATH *> $null; ' +
            'if (-not $?) { exit 1 }; ' +
            'if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }; ' +
            'exit 0 ' +
            '} catch { exit 1 }')

        $process = [Diagnostics.Process]::Start($processStartInfo)
        if ($null -eq $process) {
            Stop-AuthenticodeBlocked -Message 'Windows 发布签名钩子进程未能启动。'
        }
        if (-not $process.WaitForExit($Timeout * 1000)) {
            try {
                $process.Kill($true)
            }
            catch {
            }
            Stop-AuthenticodeBlocked `
                -Message "Windows 发布签名钩子超过 $Timeout 秒，已终止。"
        }
        if ($process.ExitCode -ne 0) {
            Stop-AuthenticodeBlocked `
                -Message "Windows 发布签名钩子失败，退出码为 $($process.ExitCode)；为避免泄露凭据，未回显钩子输出。"
        }
    }
    finally {
        if ($null -ne $process) {
            $process.Dispose()
        }
        [Environment]::SetEnvironmentVariable(
            'TGF_WINDOWS_SIGN_HOOK_PATH',
            $previousHookPath,
            [EnvironmentVariableTarget]::Process)
        [Environment]::SetEnvironmentVariable(
            'TGF_WINDOWS_UNSIGNED_PLAYER_PATH',
            $previousPlayerPath,
            [EnvironmentVariableTarget]::Process)
    }
}

function Invoke-WindowsAuthenticodeSigning {
    if (-not $IsWindows) {
        Stop-AuthenticodeBlocked -Message 'Windows Authenticode 门禁只能在 Windows Runner 上执行。'
    }

    $resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path.TrimEnd(
        [IO.Path]::DirectorySeparatorChar,
        [IO.Path]::AltDirectorySeparatorChar)
    if (-not (Test-Path -LiteralPath (Join-Path $resolvedProject 'ProjectSettings\ProjectVersion.txt') -PathType Leaf)) {
        Stop-AuthenticodeBlocked -Message "项目路径无效：$resolvedProject。"
    }

    $reportDirectory = Join-Path $resolvedProject 'Artifacts\BuildReports'
    $reportPath = Join-Path $reportDirectory 'release-windows-authenticode.json'
    if (Test-Path -LiteralPath $reportPath -PathType Leaf) {
        Remove-Item -LiteralPath $reportPath -Force
    }

    Assert-RequiredEnvironment

    $configuredPlayer = if (-not [string]::IsNullOrWhiteSpace($PlayerPath)) {
        $PlayerPath
    }
    elseif (-not [string]::IsNullOrWhiteSpace($env:TGF_WINDOWS_UNSIGNED_PLAYER_PATH)) {
        $env:TGF_WINDOWS_UNSIGNED_PLAYER_PATH
    }
    else {
        'Builds\Release\Windows\TGFFramework.exe'
    }

    $expectedCertificateSha256 = Get-ExpectedCertificateSha256
    $timestampUri = Get-TimestampUri
    $layoutBeforeSigning = Get-PlayerLayout `
        -ResolvedProjectPath $resolvedProject `
        -ConfiguredPlayerPath $configuredPlayer
    $hookPath = Get-SigningHookPath -ResolvedProjectPath $resolvedProject
    if ([string]::Equals(
            $hookPath,
            $layoutBeforeSigning.PlayerPath,
            [StringComparison]::OrdinalIgnoreCase)) {
        Stop-AuthenticodeBlocked -Message '签名钩子不得与待签名 Player 是同一文件。'
    }

    Invoke-SigningHook `
        -HookPath $hookPath `
        -UnsignedPlayerPath $layoutBeforeSigning.PlayerPath `
        -Timeout $TimeoutSeconds

    $layoutAfterSigning = Get-PlayerLayout `
        -ResolvedProjectPath $resolvedProject `
        -ConfiguredPlayerPath $layoutBeforeSigning.PlayerPath
    Assert-ImmutablePlayerLayout `
        -BeforeFiles @($layoutBeforeSigning.ImmutableFiles) `
        -AfterFiles @($layoutAfterSigning.ImmutableFiles)
    if (-not [string]::Equals(
            $layoutBeforeSigning.DataDirectory,
            $layoutAfterSigning.DataDirectory,
            [StringComparison]::OrdinalIgnoreCase) -or
        $layoutBeforeSigning.ManifestSha256 -cne $layoutAfterSigning.ManifestSha256 -or
        $layoutBeforeSigning.ProfileId -cne $layoutAfterSigning.ProfileId -or
        $layoutBeforeSigning.SourceRevision -cne $layoutAfterSigning.SourceRevision -or
        $layoutBeforeSigning.BuildNumber -cne $layoutAfterSigning.BuildNumber) {
        Stop-AuthenticodeBlocked -Message '签名钩子改写了 Player/Data 布局或内嵌构建身份。'
    }

    $signedPlayerInfo = Get-Item -LiteralPath $layoutAfterSigning.PlayerPath
    if ($signedPlayerInfo.Length -le 0) {
        Stop-AuthenticodeBlocked -Message '签名后的 Windows Player 为空。'
    }

    $signatureCommand = Get-Command `
        -Name 'Get-AuthenticodeSignature' `
        -CommandType Cmdlet `
        -ErrorAction SilentlyContinue
    if ($null -eq $signatureCommand) {
        Stop-AuthenticodeBlocked -Message '当前 Windows PowerShell 环境缺少 Get-AuthenticodeSignature。'
    }

    $signatures = @(Get-AuthenticodeSignature `
            -LiteralPath $layoutAfterSigning.PlayerPath `
            -ErrorAction Stop)
    if ($signatures.Count -ne 1) {
        Stop-AuthenticodeBlocked `
            -Message "Windows Player 必须返回唯一 Authenticode 签名结果，实际数量为 $($signatures.Count)。"
    }

    $signature = $signatures[0]
    if ([string]$signature.Status -cne 'Valid') {
        Stop-AuthenticodeBlocked `
            -Message "Windows Player Authenticode 状态不是 Valid：$($signature.Status)。"
    }
    if ($signature.PSObject.Properties.Name -notcontains 'SignatureType' -or
        [string]$signature.SignatureType -cne 'Authenticode') {
        Stop-AuthenticodeBlocked -Message 'Windows Player 没有内嵌 Authenticode 签名。'
    }
    if ($null -eq $signature.SignerCertificate) {
        Stop-AuthenticodeBlocked -Message 'Windows Player 没有唯一签名证书。'
    }

    $actualCertificateSha256 = Get-CertificateSha256 `
        -Certificate $signature.SignerCertificate
    if ($actualCertificateSha256 -cne $expectedCertificateSha256) {
        Stop-AuthenticodeBlocked `
            -Message 'Windows Player 签名证书 SHA-256 与受信环境指纹不一致。'
    }
    if ($null -eq $signature.TimeStamperCertificate) {
        Stop-AuthenticodeBlocked -Message 'Windows Player Authenticode 签名缺少时间戳证书。'
    }

    $timestampCertificateSha256 = Get-CertificateSha256 `
        -Certificate $signature.TimeStamperCertificate
    $fileSha256 = (Get-FileHash `
            -LiteralPath $layoutAfterSigning.PlayerPath `
            -Algorithm SHA256).Hash.ToLowerInvariant()
    $immutableLayoutSha256 = Get-ImmutablePlayerLayoutSha256 `
        -Files @($layoutAfterSigning.ImmutableFiles)
    if ($fileSha256 -notmatch '^[0-9a-f]{64}$' -or
        (Get-Item -LiteralPath $layoutAfterSigning.PlayerPath).Length -le 0) {
        Stop-AuthenticodeBlocked -Message '签名后的 Windows Player 非空 SHA-256 证据无效。'
    }

    New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
    $report = [ordered]@{
        schemaVersion = 1
        sourceRevision = $layoutAfterSigning.SourceRevision
        buildNumber = $layoutAfterSigning.BuildNumber
        profileId = $layoutAfterSigning.ProfileId
        playerPath = $layoutAfterSigning.PlayerPath
        fileSha256 = $fileSha256
        immutableLayoutFileCount = @($layoutAfterSigning.ImmutableFiles).Count
        immutableLayoutSha256 = $immutableLayoutSha256
        cert = [ordered]@{
            sha256 = $actualCertificateSha256
            subject = $signature.SignerCertificate.Subject
            issuer = $signature.SignerCertificate.Issuer
            serialNumber = $signature.SignerCertificate.SerialNumber
            notBeforeUtc = $signature.SignerCertificate.NotBefore.ToUniversalTime().ToString('O')
            notAfterUtc = $signature.SignerCertificate.NotAfter.ToUniversalTime().ToString('O')
        }
        timestamp = [ordered]@{
            url = $timestampUri.AbsoluteUri
            certificateSha256 = $timestampCertificateSha256
            subject = $signature.TimeStamperCertificate.Subject
            issuer = $signature.TimeStamperCertificate.Issuer
            serialNumber = $signature.TimeStamperCertificate.SerialNumber
            notBeforeUtc = $signature.TimeStamperCertificate.NotBefore.ToUniversalTime().ToString('O')
            notAfterUtc = $signature.TimeStamperCertificate.NotAfter.ToUniversalTime().ToString('O')
        }
        verifiedAtUtc = [DateTime]::UtcNow.ToString('O')
    }
    $report | ConvertTo-Json -Depth 8 |
        Set-Content -LiteralPath $reportPath -Encoding utf8NoBOM
    if (-not (Test-Path -LiteralPath $reportPath -PathType Leaf) -or
        (Get-Item -LiteralPath $reportPath).Length -le 0) {
        Stop-AuthenticodeBlocked -Message 'Windows Authenticode 验证报告未能写出。'
    }

    Write-Output (
        '[FRAMEWORK_WINDOWS_AUTHENTICODE_READY] ' +
        "profile=$($layoutAfterSigning.ProfileId) " +
        "build=$($layoutAfterSigning.BuildNumber) " +
        "sourceRevision=$($layoutAfterSigning.SourceRevision) " +
        "fileSha256=$fileSha256 " +
        "certSha256=$actualCertificateSha256 " +
        "report=$reportPath")
}

try {
    Invoke-WindowsAuthenticodeSigning
}
catch {
    $failureMessage = $_.Exception.Message
    if ($failureMessage.StartsWith($script:BlockedMarker, [StringComparison]::Ordinal)) {
        throw
    }

    throw "$script:BlockedMarker $failureMessage"
}

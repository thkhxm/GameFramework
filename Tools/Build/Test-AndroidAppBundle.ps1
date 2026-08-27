[CmdletBinding()]
param(
    [string]$AabPath = (Join-Path $PSScriptRoot '..\..\Builds\Release\Android\TGFFramework.aab'),

    [string]$ExpectedManifestPath = (Join-Path $PSScriptRoot '..\..\Assets\StreamingAssets\tgf\BuildManifest.json'),

    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path,

    [string]$JarsignerPath = 'jarsigner',

    [string]$ExpectedCertificateSha256 = $env:TGF_ANDROID_CERTIFICATE_SHA256,

    [switch]$RequireTrustedCertificate
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

function Read-ZipEntryBytes {
    param(
        [Parameter(Mandatory = $true)]
        [IO.Compression.ZipArchiveEntry]$Entry
    )

    $stream = $Entry.Open()
    $memory = [IO.MemoryStream]::new()
    try {
        $stream.CopyTo($memory)
        return $memory.ToArray()
    }
    finally {
        $memory.Dispose()
        $stream.Dispose()
    }
}

function Convert-BytesToUtf8 {
    param(
        [Parameter(Mandatory = $true)]
        [byte[]]$Bytes
    )

    return [Text.Encoding]::UTF8.GetString($Bytes)
}

function Assert-UriScheme {
    param(
        [Parameter(Mandatory = $true)]
        [string]$Value,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedScheme,

        [Parameter(Mandatory = $true)]
        [string]$Field
    )

    $uri = $null
    if (-not [Uri]::TryCreate($Value, [UriKind]::Absolute, [ref]$uri) -or
        -not [string]::Equals($uri.Scheme, $ExpectedScheme, [StringComparison]::OrdinalIgnoreCase) -or
        [string]::IsNullOrWhiteSpace($uri.Host)) {
        throw "release-android BuildManifest 的 $Field 必须是有效 $ExpectedScheme 地址。"
    }
}

function Get-CertificateFingerprint {
    param(
        [Parameter(Mandatory = $true)]
        [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate
    )

    $sha256 = [Security.Cryptography.SHA256]::Create()
    try {
        return [Convert]::ToHexString($sha256.ComputeHash($Certificate.RawData)).ToLowerInvariant()
    }
    finally {
        $sha256.Dispose()
    }
}

function Test-CertificateSelfSignature {
    param(
        [Parameter(Mandatory = $true)]
        [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate
    )

    $subjectName = [Convert]::ToHexString($Certificate.SubjectName.RawData)
    $issuerName = [Convert]::ToHexString($Certificate.IssuerName.RawData)
    if (-not [string]::Equals($subjectName, $issuerName, [StringComparison]::Ordinal)) {
        return $false
    }

    try {
        $readerOptions = [System.Formats.Asn1.AsnReaderOptions]::new()
        $reader = [System.Formats.Asn1.AsnReader]::new(
            $Certificate.RawData,
            [System.Formats.Asn1.AsnEncodingRules]::DER,
            $readerOptions)
        $certificateSequence = $reader.ReadSequence($null)
        $tbsCertificate = $certificateSequence.ReadEncodedValue().ToArray()
        $algorithmSequence = $certificateSequence.ReadSequence($null)
        $signatureAlgorithmOid = $algorithmSequence.ReadObjectIdentifier($null)
        $unusedBitCount = 0
        $signature = $certificateSequence.ReadBitString([ref]$unusedBitCount, $null)
        $certificateSequence.ThrowIfNotEmpty()
        $reader.ThrowIfNotEmpty()
        if ($unusedBitCount -ne 0) {
            return $false
        }
    }
    catch {
        return $false
    }

    $hashAlgorithm = switch ($signatureAlgorithmOid) {
        '1.2.840.113549.1.1.11' { [Security.Cryptography.HashAlgorithmName]::SHA256 }
        '1.2.840.113549.1.1.12' { [Security.Cryptography.HashAlgorithmName]::SHA384 }
        '1.2.840.113549.1.1.13' { [Security.Cryptography.HashAlgorithmName]::SHA512 }
        '1.2.840.10045.4.3.2' { [Security.Cryptography.HashAlgorithmName]::SHA256 }
        '1.2.840.10045.4.3.3' { [Security.Cryptography.HashAlgorithmName]::SHA384 }
        '1.2.840.10045.4.3.4' { [Security.Cryptography.HashAlgorithmName]::SHA512 }
        default { return $false }
    }

    $rsa = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey(
        $Certificate)
    if ($null -ne $rsa) {
        try {
            return $rsa.VerifyData(
                $tbsCertificate,
                $signature,
                $hashAlgorithm,
                [Security.Cryptography.RSASignaturePadding]::Pkcs1)
        }
        finally {
            $rsa.Dispose()
        }
    }

    $ecdsa = [Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPublicKey(
        $Certificate)
    if ($null -ne $ecdsa) {
        try {
            return $ecdsa.VerifyData(
                $tbsCertificate,
                $signature,
                $hashAlgorithm,
                [Security.Cryptography.DSASignatureFormat]::Rfc3279DerSequence)
        }
        finally {
            $ecdsa.Dispose()
        }
    }

    return $false
}

function Assert-SignerCertificate {
    param(
        [Parameter(Mandatory = $true)]
        [Security.Cryptography.X509Certificates.X509Certificate2]$Certificate
    )

    $now = [DateTime]::UtcNow
    if ($Certificate.NotBefore.ToUniversalTime() -gt $now -or
        $Certificate.NotAfter.ToUniversalTime() -lt $now) {
        throw "AAB 签名证书当前无效：subject=$($Certificate.Subject)。"
    }

    $allowedCertificateSignatureAlgorithms = @(
        '1.2.840.113549.1.1.11',
        '1.2.840.113549.1.1.12',
        '1.2.840.113549.1.1.13',
        '1.2.840.10045.4.3.2',
        '1.2.840.10045.4.3.3',
        '1.2.840.10045.4.3.4')
    if ($allowedCertificateSignatureAlgorithms -notcontains $Certificate.SignatureAlgorithm.Value) {
        throw "AAB 签名证书使用不受支持的证书签名算法：$($Certificate.SignatureAlgorithm.Value)。"
    }

    $rsa = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPublicKey(
        $Certificate)
    if ($null -ne $rsa) {
        try {
            if ($rsa.KeySize -lt 2048) {
                throw "AAB RSA 签名证书密钥长度不足：$($rsa.KeySize)。"
            }
        }
        finally {
            $rsa.Dispose()
        }

        return
    }

    $ecdsa = [Security.Cryptography.X509Certificates.ECDsaCertificateExtensions]::GetECDsaPublicKey(
        $Certificate)
    if ($null -ne $ecdsa) {
        try {
            if ($ecdsa.KeySize -lt 256) {
                throw "AAB ECDSA 签名证书密钥长度不足：$($ecdsa.KeySize)。"
            }
        }
        finally {
            $ecdsa.Dispose()
        }

        return
    }

    throw "AAB 签名证书使用不受支持的公钥算法：$($Certificate.PublicKey.Oid.Value)。"
}

function Resolve-JarsignerExecutable {
    param(
        [Parameter(Mandatory = $true)]
        [string]$ConfiguredPath,

        [Parameter(Mandatory = $true)]
        [string]$UnityVersion
    )

    if (-not [string]::Equals($ConfiguredPath, 'jarsigner', [StringComparison]::OrdinalIgnoreCase)) {
        $explicitCommand = Get-Command `
            -Name $ConfiguredPath `
            -CommandType Application `
            -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($null -eq $explicitCommand) {
            throw "[FRAMEWORK_ANDROID_AAB_BLOCKED] 显式 jarsigner 不存在：$ConfiguredPath。"
        }

        return $explicitCommand.Source
    }

    $unityCommand = Get-Command -Name 'unity' -CommandType Application -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if ($null -eq $unityCommand) {
        throw '[FRAMEWORK_ANDROID_AAB_BLOCKED] 未找到锁定的 Unity CLI，无法解析当前 Editor Android OpenJDK。'
    }

    $editorPathText = @(& $unityCommand.Source `
            'editors' `
            'path' `
            $UnityVersion `
            '--non-interactive' `
            '--format' `
            'json' 2>&1 |
            ForEach-Object { $_.ToString() }) -join [Environment]::NewLine
    if ($LASTEXITCODE -ne 0) {
        throw "[FRAMEWORK_ANDROID_AAB_BLOCKED] Unity CLI 无法解析 Editor $UnityVersion 安装路径。输出：$editorPathText"
    }

    try {
        $editorPathResult = $editorPathText | ConvertFrom-Json -ErrorAction Stop
    }
    catch {
        throw "[FRAMEWORK_ANDROID_AAB_BLOCKED] Unity CLI 返回的 Editor 路径 JSON 无法解析：$($_.Exception.Message)"
    }

    if (-not $editorPathResult.success -or
        [string]::IsNullOrWhiteSpace([string]$editorPathResult.data.path)) {
        throw "[FRAMEWORK_ANDROID_AAB_BLOCKED] Unity CLI 没有返回 Editor $UnityVersion 安装路径。"
    }

    $editorRoot = [IO.Path]::GetFullPath([string]$editorPathResult.data.path)
    $candidatePaths = @(
        (Join-Path $editorRoot 'Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK\bin\jarsigner.exe'),
        (Join-Path $editorRoot 'Editor/Data/PlaybackEngines/AndroidPlayer/OpenJDK/bin/jarsigner'),
        (Join-Path $editorRoot 'Unity.app/Contents/PlaybackEngines/AndroidPlayer/OpenJDK/bin/jarsigner'),
        (Join-Path $editorRoot 'Editor/Unity.app/Contents/PlaybackEngines/AndroidPlayer/OpenJDK/bin/jarsigner'))
    foreach ($candidatePath in $candidatePaths) {
        if (Test-Path -LiteralPath $candidatePath -PathType Leaf) {
            return (Resolve-Path -LiteralPath $candidatePath).Path
        }
    }

    throw "[FRAMEWORK_ANDROID_AAB_BLOCKED] Unity $UnityVersion 没有安装带 OpenJDK 的 Android 模块。"
}

if (-not (Test-Path -LiteralPath $AabPath -PathType Leaf)) {
    throw '未找到 release-android AAB，请先构建 release-android 或显式传入 -AabPath。'
}

$resolvedAabPath = (Resolve-Path -LiteralPath $AabPath).Path
if (-not $resolvedAabPath.EndsWith('.aab', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Android App Bundle 门禁只接受 .aab：$resolvedAabPath。"
}

if (-not (Test-Path -LiteralPath $ExpectedManifestPath -PathType Leaf)) {
    throw "缺少本轮预期 BuildManifest：$ExpectedManifestPath。"
}

$resolvedExpectedManifestPath = (Resolve-Path -LiteralPath $ExpectedManifestPath).Path
$expectedManifestJson = Get-Content -LiteralPath $resolvedExpectedManifestPath -Raw
$expectedManifest = $expectedManifestJson | ConvertFrom-Json -ErrorAction Stop
$resolvedProjectPath = (Resolve-Path -LiteralPath $ProjectPath).Path

Add-Type -AssemblyName System.IO.Compression.FileSystem
Add-Type -AssemblyName System.Security.Cryptography.Pkcs
$archive = [IO.Compression.ZipFile]::OpenRead($resolvedAabPath)
try {
    $entryNames = [Collections.Generic.HashSet[string]]::new([StringComparer]::OrdinalIgnoreCase)
    foreach ($entry in $archive.Entries) {
        $normalizedName = $entry.FullName.Replace('\', '/')
        if (-not $entryNames.Add($normalizedName)) {
            throw "AAB 包含重复 ZIP 条目：$normalizedName。"
        }
    }

    foreach ($requiredEntry in @(
            'BundleConfig.pb',
            'base/manifest/AndroidManifest.xml',
            'base/dex/classes.dex',
            'META-INF/MANIFEST.MF')) {
        $entry = $archive.GetEntry($requiredEntry)
        if ($null -eq $entry -or $entry.Length -le 0) {
            throw "AAB 缺少非空必需条目：$requiredEntry。"
        }
    }

    $il2CppEntries = @($archive.Entries | Where-Object {
            $_.FullName.Replace('\', '/') -match '^base/lib/(?<abi>[^/]+)/libil2cpp\.so$' -and
            $_.Length -gt 0
        })
    if ($il2CppEntries.Count -eq 0) {
        throw 'AAB base 模块缺少非空 libil2cpp.so。'
    }

    $abis = [Collections.Generic.List[string]]::new()
    foreach ($il2CppEntry in $il2CppEntries) {
        $match = [Regex]::Match(
            $il2CppEntry.FullName.Replace('\', '/'),
            '^base/lib/(?<abi>[^/]+)/libil2cpp\.so$')
        $abi = $match.Groups['abi'].Value
        $unityEntry = $archive.GetEntry("base/lib/$abi/libunity.so")
        if ($null -eq $unityEntry -or $unityEntry.Length -le 0) {
            throw "AAB 的 $abi ABI 缺少与 libil2cpp.so 配套的非空 libunity.so。"
        }

        $abis.Add($abi)
    }

    $distinctAbis = @($abis | Sort-Object -Unique)
    if ($distinctAbis.Count -ne 1 -or $distinctAbis[0] -ne 'arm64-v8a') {
        throw "AAB 必须严格保持项目锁定的单一 ARM64 ABI，实际为：$($distinctAbis -join ',')。"
    }

    $manifestEntries = @($archive.Entries | Where-Object {
            $entryPath = $_.FullName.Replace('\', '/')
            $entryPath.StartsWith('base/assets/', [StringComparison]::OrdinalIgnoreCase) -and
            $entryPath.EndsWith('/tgf/BuildManifest.json', [StringComparison]::OrdinalIgnoreCase)
        })
    if ($manifestEntries.Count -ne 1 -or $manifestEntries[0].Length -le 0) {
        throw "AAB 必须内置唯一非空 tgf/BuildManifest.json，实际数量为 $($manifestEntries.Count)。"
    }

    $embeddedManifestBytes = Read-ZipEntryBytes -Entry $manifestEntries[0]
    $embeddedManifest = Convert-BytesToUtf8 -Bytes $embeddedManifestBytes |
        ConvertFrom-Json -ErrorAction Stop

    $signatureFileEntries = @($archive.Entries | Where-Object {
            $_.FullName.Replace('\', '/') -match '^META-INF/[^/]+\.SF$' -and $_.Length -gt 0
        })
    $signatureBlockEntries = @($archive.Entries | Where-Object {
            $_.FullName.Replace('\', '/') -match '^META-INF/[^/]+\.(RSA|DSA|EC)$' -and $_.Length -gt 0
        })
    if ($signatureFileEntries.Count -eq 0 -or $signatureBlockEntries.Count -eq 0) {
        throw 'AAB 缺少非空 JAR .SF 或签名块文件。'
    }

    $manifestText = Convert-BytesToUtf8 -Bytes (
        Read-ZipEntryBytes -Entry $archive.GetEntry('META-INF/MANIFEST.MF'))
    if ($manifestText -match '(?im)^(MD5|SHA-?1)-Digest:') {
        throw 'AAB JAR 清单包含已禁用或过时的 MD5/SHA-1 条目摘要。'
    }

    if ($manifestText -notmatch '(?im)^SHA-256-Digest:') {
        throw 'AAB JAR 清单没有使用 SHA-256 条目摘要。'
    }

    foreach ($signatureFileEntry in $signatureFileEntries) {
        $signatureFileText = Convert-BytesToUtf8 -Bytes (
            Read-ZipEntryBytes -Entry $signatureFileEntry)
        if ($signatureFileText -match '(?im)^(MD5|SHA-?1)-Digest') {
            throw "AAB 签名文件 $($signatureFileEntry.FullName) 使用过时摘要。"
        }
    }

    $signerFingerprints = [Collections.Generic.HashSet[string]]::new(
        [StringComparer]::OrdinalIgnoreCase)
    $allowedDigestAlgorithms = [Collections.Generic.HashSet[string]]::new(
        [string[]]@(
            '2.16.840.1.101.3.4.2.1',
            '2.16.840.1.101.3.4.2.2',
            '2.16.840.1.101.3.4.2.3'),
        [StringComparer]::Ordinal)
    $allowedSignatureAlgorithms = [Collections.Generic.HashSet[string]]::new(
        [string[]]@(
            '1.2.840.113549.1.1.1',
            '1.2.840.113549.1.1.11',
            '1.2.840.113549.1.1.12',
            '1.2.840.113549.1.1.13',
            '1.2.840.10045.4.3.2',
            '1.2.840.10045.4.3.3',
            '1.2.840.10045.4.3.4'),
        [StringComparer]::Ordinal)
    $allSignerCertificatesSelfSigned = $true
    $hasTimestampSigner = $false
    foreach ($signatureBlockEntry in $signatureBlockEntries) {
        $signatureBaseName = [IO.Path]::GetFileNameWithoutExtension(
            $signatureBlockEntry.FullName)
        $matchingSignatureFiles = @($signatureFileEntries | Where-Object {
                [string]::Equals(
                    [IO.Path]::GetFileNameWithoutExtension($_.FullName),
                    $signatureBaseName,
                    [StringComparison]::OrdinalIgnoreCase)
            })
        if ($matchingSignatureFiles.Count -ne 1) {
            throw "AAB 签名块 $($signatureBlockEntry.FullName) 没有唯一同名 .SF 文件。"
        }

        $signatureFileBytes = Read-ZipEntryBytes -Entry $matchingSignatureFiles[0]
        $contentInfo = [Security.Cryptography.Pkcs.ContentInfo]::new($signatureFileBytes)
        $signedCms = [Security.Cryptography.Pkcs.SignedCms]::new($contentInfo, $true)
        try {
            $signedCms.Decode((Read-ZipEntryBytes -Entry $signatureBlockEntry))
            $signedCms.CheckSignature($true)
        }
        catch {
            throw "AAB 签名块 $($signatureBlockEntry.FullName) 无法验证同名 .SF：$($_.Exception.Message)"
        }

        if ($signedCms.SignerInfos.Count -eq 0) {
            throw "AAB 签名块 $($signatureBlockEntry.FullName) 没有签名者。"
        }

        foreach ($signerInfo in $signedCms.SignerInfos) {
            if ($signerInfo.CounterSignerInfos.Count -gt 0) {
                $hasTimestampSigner = $true
            }
            foreach ($unsignedAttribute in $signerInfo.UnsignedAttributes) {
                if ($unsignedAttribute.Oid.Value -eq '1.2.840.113549.1.9.16.2.14') {
                    $hasTimestampSigner = $true
                }
            }

            if (-not $allowedDigestAlgorithms.Contains($signerInfo.DigestAlgorithm.Value)) {
                throw "AAB 签名块使用不受支持的摘要算法：$($signerInfo.DigestAlgorithm.Value)。"
            }

            if (-not $allowedSignatureAlgorithms.Contains($signerInfo.SignatureAlgorithm.Value)) {
                throw "AAB 签名块使用不受支持的签名算法：$($signerInfo.SignatureAlgorithm.Value)。"
            }

            if ($null -eq $signerInfo.Certificate) {
                throw "AAB 签名块 $($signatureBlockEntry.FullName) 没有内嵌签名证书。"
            }

            Assert-SignerCertificate -Certificate $signerInfo.Certificate
            if (-not (Test-CertificateSelfSignature -Certificate $signerInfo.Certificate)) {
                $allSignerCertificatesSelfSigned = $false
            }

            [void]$signerFingerprints.Add((Get-CertificateFingerprint -Certificate $signerInfo.Certificate))
        }
    }
}
finally {
    $archive.Dispose()
}

foreach ($requiredField in @(
        'profileId',
        'target',
        'serverEnvironment',
        'primaryResourceUrl',
        'serverEndpoint',
        'unityVersion',
        'buildNumber',
        'sourceRevision',
        'manifestSha256')) {
    if ($embeddedManifest.PSObject.Properties.Name -notcontains $requiredField -or
        [string]::IsNullOrWhiteSpace([string]$embeddedManifest.$requiredField)) {
        throw "AAB 内置 BuildManifest 缺少 $requiredField。"
    }
}

if ([string]$embeddedManifest.profileId -ne 'release-android' -or
    [string]$embeddedManifest.target -ne 'Android' -or
    [string]$embeddedManifest.serverEnvironment -ne 'Production') {
    throw 'AAB 内置 BuildManifest 不是 release-android/Android/Production 组合。'
}

if ([string]$embeddedManifest.manifestSha256 -notmatch '^[0-9a-f]{64}$') {
    throw 'AAB 内置 BuildManifest manifestSha256 格式无效。'
}

Assert-UriScheme `
    -Value ([string]$embeddedManifest.primaryResourceUrl) `
    -ExpectedScheme 'https' `
    -Field 'primaryResourceUrl'
Assert-UriScheme `
    -Value ([string]$embeddedManifest.serverEndpoint) `
    -ExpectedScheme 'wss' `
    -Field 'serverEndpoint'

$expectedFields = @($expectedManifest.PSObject.Properties.Name | Sort-Object)
$embeddedFields = @($embeddedManifest.PSObject.Properties.Name | Sort-Object)
if ([string]::Join('|', $expectedFields) -ne [string]::Join('|', $embeddedFields)) {
    throw 'AAB 内置 BuildManifest 与本轮预期清单的字段集合不一致。'
}

foreach ($field in $expectedFields) {
    if ([string]$expectedManifest.$field -ne [string]$embeddedManifest.$field) {
        throw "AAB 内置 BuildManifest 的 $field 与本轮预期身份不一致。"
    }
}

$normalizedExpectedFingerprint = $ExpectedCertificateSha256 -replace '[:\s]', ''
if (-not [string]::IsNullOrWhiteSpace($normalizedExpectedFingerprint) -and
    $normalizedExpectedFingerprint -notmatch '^[0-9a-fA-F]{64}$') {
    throw '预期 Android 签名证书 SHA-256 必须是六十四位十六进制，可包含冒号或空白分隔。'
}

if ($RequireTrustedCertificate -and [string]::IsNullOrWhiteSpace($normalizedExpectedFingerprint)) {
    throw '[FRAMEWORK_ANDROID_AAB_BLOCKED] 已要求绑定受信任发布证书，但未注入 TGF_ANDROID_CERTIFICATE_SHA256 或 -ExpectedCertificateSha256。'
}

if (-not [string]::IsNullOrWhiteSpace($normalizedExpectedFingerprint) -and
    ($signerFingerprints.Count -ne 1 -or
        -not $signerFingerprints.Contains($normalizedExpectedFingerprint))) {
    throw "AAB 签名证书与预期 SHA-256 不一致，实际为：$([string]::Join(',', $signerFingerprints))。"
}

$resolvedJarsignerPath = Resolve-JarsignerExecutable `
    -ConfiguredPath $JarsignerPath `
    -UnityVersion ([string]$embeddedManifest.unityVersion)

$reportDirectory = Join-Path $resolvedProjectPath 'Artifacts\BuildReports'
New-Item -ItemType Directory -Path $reportDirectory -Force | Out-Null
$jarsignerLogPath = Join-Path $reportDirectory 'release-android-aab-jarsigner.log'
$jarsignerOutput = @(& $resolvedJarsignerPath `
        '-J-Duser.language=en' `
        '-J-Duser.country=US' `
        '-verify' `
        '-strict' `
        '-verbose:summary' `
        '-certs' `
        $resolvedAabPath 2>&1 |
        Tee-Object -FilePath $jarsignerLogPath |
        ForEach-Object { $_.ToString() })
$jarsignerExitCode = $LASTEXITCODE
$jarsignerText = $jarsignerOutput -join [Environment]::NewLine
if ([string]::IsNullOrWhiteSpace($jarsignerText)) {
    throw "jarsigner 没有写出可审计的校验结果，请检查：$jarsignerLogPath。"
}

if ($jarsignerExitCode -ne 0 -and $jarsignerExitCode -ne 4) {
    throw "jarsigner 严格校验失败，退出码为 $jarsignerExitCode；请检查：$jarsignerLogPath。"
}

if ($jarsignerExitCode -eq 4) {
    $hasDisallowedCodeFourReason = $jarsignerText -match '(?im)(certificate|timestamp).*(has expired|is not yet valid)' -or
        $jarsignerText -match '(?im)algorithm.*(disabled|security risk)' -or
        $jarsignerText -match '(?im)timestamp.*(invalid|chain)'
    if (-not $allSignerCertificatesSelfSigned -or
        $hasTimestampSigner -or
        $hasDisallowedCodeFourReason -or
        $jarsignerText -notmatch '(?im)signer certificate is self[- ]signed') {
        throw "jarsigner 严格校验返回退出码 4，但未能唯一归因于已密码学验证的 Android 自签名证书。请检查：$jarsignerLogPath。"
    }

    # Android 应用签名证书通常自签名，证书有效期、密钥强度与摘要已在上方独立门禁。
    Write-Warning 'jarsigner 严格校验返回证书链/自签名类退出码 4；已完成证书有效期、密钥强度和摘要算法独立校验。'
}

$aabFile = Get-Item -LiteralPath $resolvedAabPath
$aabSha256 = (Get-FileHash -LiteralPath $resolvedAabPath -Algorithm SHA256).Hash.ToLowerInvariant()
$fingerprintList = @($signerFingerprints | Sort-Object)
$report = [ordered]@{
    schemaVersion = 1
    aabPath = $resolvedAabPath
    aabBytes = $aabFile.Length
    aabSha256 = $aabSha256
    entryCount = $entryNames.Count
    abis = @($abis | Sort-Object -Unique)
    profileId = [string]$embeddedManifest.profileId
    buildNumber = [string]$embeddedManifest.buildNumber
    sourceRevision = [string]$embeddedManifest.sourceRevision
    manifestSha256 = [string]$embeddedManifest.manifestSha256
    signerCertificateSha256 = $fingerprintList
    trustedCertificateBound = -not [string]::IsNullOrWhiteSpace($normalizedExpectedFingerprint)
    jarsignerPath = $resolvedJarsignerPath
    jarsignerExitCode = $jarsignerExitCode
    verifiedAtUtc = [DateTime]::UtcNow.ToString('O')
}
$reportPath = Join-Path $reportDirectory 'release-android-aab-verification.json'
$report | ConvertTo-Json -Depth 8 |
    Set-Content -LiteralPath $reportPath -Encoding utf8NoBOM

$trustedCertificateBound = -not [string]::IsNullOrWhiteSpace($normalizedExpectedFingerprint)
$certificateEvidence = [string]::Join(',', $fingerprintList)
$abiEvidence = [string]::Join(',', @($abis | Sort-Object -Unique))
$readyMarker = if ($trustedCertificateBound) {
    '[FRAMEWORK_ANDROID_AAB_READY]'
}
else {
    '[FRAMEWORK_ANDROID_AAB_BUILD_ONLY_READY]'
}
Write-Output "$readyMarker profile=$($embeddedManifest.profileId) build=$($embeddedManifest.buildNumber) manifestSha256=$($embeddedManifest.manifestSha256) aabSha256=$aabSha256 abis=$abiEvidence certSha256=$certificateEvidence trusted=$trustedCertificateBound report=$reportPath"

Set-StrictMode -Version 3.0
$ErrorActionPreference = 'Stop'
if ($PSVersionTable.PSVersion.Major -lt 7)
{
    throw 'SDK 工具要求 PowerShell 7 或更高版本。'
}

function Throw-SdkToolingError
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Code,

        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    throw "[$Code] $Message"
}

function Get-Sha256HexFromBytes
{
    param(
        [Parameter(Mandatory = $true)]
        [byte[]]$Bytes
    )

    $algorithm = [System.Security.Cryptography.SHA256]::Create()
    try
    {
        return [Convert]::ToHexString($algorithm.ComputeHash($Bytes)).ToLowerInvariant()
    }
    finally
    {
        $algorithm.Dispose()
    }
}

function Get-FileSha256Hex
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $resolvedPath = (Resolve-Path -LiteralPath $Path).Path
    $stream = [System.IO.File]::OpenRead($resolvedPath)
    $algorithm = [System.Security.Cryptography.SHA256]::Create()
    try
    {
        return [Convert]::ToHexString($algorithm.ComputeHash($stream)).ToLowerInvariant()
    }
    finally
    {
        $algorithm.Dispose()
        $stream.Dispose()
    }
}

function Get-Utf8Bytes
{
    param(
        [Parameter(Mandatory = $true)]
        [AllowEmptyString()]
        [string]$Text
    )

    return [System.Text.UTF8Encoding]::new($false).GetBytes($Text)
}

function Assert-NoDuplicateJsonProperty
{
    param(
        [Parameter(Mandatory = $true)]
        [System.Text.Json.JsonElement]$Element,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath
    )

    if ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Object)
    {
        $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($property in $Element.EnumerateObject())
        {
            if (-not $seen.Add($property.Name))
            {
                Throw-SdkToolingError -Code 'SDK_JSON_DUPLICATE_PROPERTY' -Message "$JsonPath 包含重复字段：$($property.Name)"
            }

            Assert-NoDuplicateJsonProperty -Element $property.Value -JsonPath "$JsonPath.$($property.Name)"
        }

        return
    }

    if ($Element.ValueKind -eq [System.Text.Json.JsonValueKind]::Array)
    {
        $index = 0
        foreach ($item in $Element.EnumerateArray())
        {
            Assert-NoDuplicateJsonProperty -Element $item -JsonPath "$JsonPath[$index]"
            $index++
        }
    }
}

function Read-SdkJsonFile
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [switch]$RequireUtf8Lf
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf))
    {
        Throw-SdkToolingError -Code 'SDK_JSON_NOT_FOUND' -Message "JSON 文件不存在：$Path"
    }

    $resolvedPath = (Resolve-Path -LiteralPath $Path).Path
    $bytes = [System.IO.File]::ReadAllBytes($resolvedPath)
    if ($bytes.Length -eq 0)
    {
        Throw-SdkToolingError -Code 'SDK_JSON_EMPTY' -Message "JSON 文件为空：$resolvedPath"
    }

    if ($RequireUtf8Lf -and $bytes.Length -ge 3 -and $bytes[0] -eq 0xef -and $bytes[1] -eq 0xbb -and $bytes[2] -eq 0xbf)
    {
        Throw-SdkToolingError -Code 'SDK_JSON_BOM' -Message "SDK JSON 必须使用 UTF-8 无 BOM：$resolvedPath"
    }

    $encoding = [System.Text.UTF8Encoding]::new($false, $true)
    try
    {
        $text = $encoding.GetString($bytes)
    }
    catch
    {
        Throw-SdkToolingError -Code 'SDK_JSON_ENCODING' -Message "JSON 不是有效 UTF-8：$resolvedPath"
    }

    if ($RequireUtf8Lf -and $text.Contains("`r"))
    {
        Throw-SdkToolingError -Code 'SDK_JSON_LINE_ENDING' -Message "SDK JSON 只能使用 LF 换行：$resolvedPath"
    }

    $documentOptions = [System.Text.Json.JsonDocumentOptions]::new()
    $documentOptions.AllowTrailingCommas = $false
    $documentOptions.CommentHandling = [System.Text.Json.JsonCommentHandling]::Disallow
    $documentOptions.MaxDepth = 64
    try
    {
        $document = [System.Text.Json.JsonDocument]::Parse($text, $documentOptions)
    }
    catch
    {
        Throw-SdkToolingError -Code 'SDK_JSON_PARSE' -Message "JSON 解析失败：$resolvedPath；$($_.Exception.Message)"
    }

    try
    {
        Assert-NoDuplicateJsonProperty -Element $document.RootElement -JsonPath '$'
        if ($document.RootElement.ValueKind -ne [System.Text.Json.JsonValueKind]::Object)
        {
            Throw-SdkToolingError -Code 'SDK_JSON_ROOT' -Message "JSON 根必须是对象：$resolvedPath"
        }
    }
    finally
    {
        $document.Dispose()
    }

    try
    {
        $data = $text | ConvertFrom-Json -AsHashtable -Depth 64
    }
    catch
    {
        Throw-SdkToolingError -Code 'SDK_JSON_PARSE' -Message "JSON 转换失败：$resolvedPath；$($_.Exception.Message)"
    }

    return [pscustomobject]@{
        Path = $resolvedPath
        Bytes = $bytes
        Text = $text
        Sha256 = Get-Sha256HexFromBytes -Bytes $bytes
        Data = $data
    }
}

function Assert-ObjectKeys
{
    param(
        [Parameter(Mandatory = $true)]
        [System.Collections.IDictionary]$Value,

        [Parameter(Mandatory = $true)]
        [string[]]$Allowed,

        [Parameter(Mandatory = $true)]
        [string[]]$Required,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath
    )

    $allowedSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($key in $Allowed)
    {
        [void]$allowedSet.Add($key)
    }

    foreach ($key in $Value.Keys)
    {
        if (-not $allowedSet.Contains([string]$key))
        {
            Throw-SdkToolingError -Code 'SDK_UNKNOWN_FIELD' -Message "$JsonPath 包含未知字段：$key"
        }
    }

    foreach ($key in $Required)
    {
        if (-not $Value.Contains($key))
        {
            Throw-SdkToolingError -Code 'SDK_REQUIRED_FIELD' -Message "$JsonPath 缺少字段：$key"
        }
    }
}

function Assert-NonEmptyString
{
    param(
        [AllowNull()]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath
    )

    if ($Value -isnot [string] -or [string]::IsNullOrWhiteSpace([string]$Value))
    {
        Throw-SdkToolingError -Code 'SDK_INVALID_STRING' -Message "$JsonPath 必须是非空字符串。"
    }
}

function Assert-NullableString
{
    param(
        [AllowNull()]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath
    )

    if ($null -ne $Value)
    {
        Assert-NonEmptyString -Value $Value -JsonPath $JsonPath
    }
}

function Assert-Integer
{
    param(
        [AllowNull()]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath,

        [long]$Minimum = [long]::MinValue
    )

    if ($Value -isnot [byte] -and $Value -isnot [int16] -and $Value -isnot [int32] -and $Value -isnot [int64])
    {
        Throw-SdkToolingError -Code 'SDK_INVALID_INTEGER' -Message "$JsonPath 必须是整数。"
    }

    if ([long]$Value -lt $Minimum)
    {
        Throw-SdkToolingError -Code 'SDK_INVALID_INTEGER' -Message "$JsonPath 不得小于 $Minimum。"
    }
}

function Get-ValidatedStringArray
{
    param(
        [AllowNull()]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath,

        [switch]$AllowEmpty
    )

    if ($Value -isnot [System.Collections.IList])
    {
        Throw-SdkToolingError -Code 'SDK_INVALID_ARRAY' -Message "$JsonPath 必须是数组。"
    }

    $result = [System.Collections.Generic.List[string]]::new()
    $seen = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $index = 0
    foreach ($item in $Value)
    {
        Assert-NonEmptyString -Value $item -JsonPath "$JsonPath[$index]"
        $stringItem = [string]$item
        if (-not $seen.Add($stringItem))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "$JsonPath 包含重复值：$stringItem"
        }

        $result.Add($stringItem)
        $index++
    }

    if (-not $AllowEmpty -and $result.Count -eq 0)
    {
        Throw-SdkToolingError -Code 'SDK_EMPTY_ARRAY' -Message "$JsonPath 不得为空。"
    }

    return $result.ToArray()
}

function Assert-StableId
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Value,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath
    )

    if ($Value -cnotmatch '^[a-z0-9][a-z0-9.-]*$')
    {
        Throw-SdkToolingError -Code 'SDK_INVALID_ID' -Message "$JsonPath 不是稳定小写 ID：$Value"
    }
}

function Assert-Sha256
{
    param(
        [AllowNull()]
        [object]$Value,

        [Parameter(Mandatory = $true)]
        [string]$JsonPath,

        [switch]$AllowNull
    )

    if ($null -eq $Value -and $AllowNull)
    {
        return
    }

    if ($Value -isnot [string] -or [string]$Value -cnotmatch '^[0-9a-f]{64}$')
    {
        Throw-SdkToolingError -Code 'SDK_INVALID_SHA256' -Message "$JsonPath 必须是小写 SHA-256。"
    }
}

function Get-OrdinalSortedStrings
{
    param(
        [AllowNull()]
        [object]$Value,

        [switch]$Descending
    )

    [string[]]$items = @($Value | ForEach-Object { [string]$_ })
    [Array]::Sort($items, [System.StringComparer]::Ordinal)
    if ($Descending)
    {
        [Array]::Reverse($items)
    }
    return $items
}

function Get-OrdinalSortedClaims
{
    param(
        [Parameter(Mandatory = $true)]
        [System.Collections.IList]$Claims
    )

    $map = [System.Collections.Generic.SortedDictionary[string, object]]::new([System.StringComparer]::Ordinal)
    foreach ($claim in $Claims)
    {
        $map.Add("$($claim.kind)`0$($claim.id)", $claim)
    }
    return $map.Values
}

function ConvertTo-CanonicalValue
{
    param(
        [AllowNull()]
        [object]$Value
    )

    if ($null -eq $Value)
    {
        return $null
    }

    if ($Value -is [System.Collections.IDictionary])
    {
        $ordered = [ordered]@{}
        $keys = @(Get-OrdinalSortedStrings -Value $Value.Keys)
        foreach ($key in $keys)
        {
            $ordered[$key] = ConvertTo-CanonicalValue -Value $Value[$key]
        }

        return $ordered
    }

    if ($Value -is [System.Collections.IList] -and $Value -isnot [string])
    {
        $items = [System.Collections.Generic.List[object]]::new()
        foreach ($item in $Value)
        {
            $items.Add((ConvertTo-CanonicalValue -Value $item))
        }

        return ,$items.ToArray()
    }

    if ($Value.GetType().FullName -eq 'System.Management.Automation.PSCustomObject')
    {
        $dictionary = [ordered]@{}
        foreach ($property in $Value.PSObject.Properties)
        {
            $dictionary[$property.Name] = $property.Value
        }

        return ConvertTo-CanonicalValue -Value $dictionary
    }

    return $Value
}

function ConvertTo-CanonicalJsonText
{
    param(
        [AllowNull()]
        [object]$Value,

        [switch]$Pretty
    )

    $canonicalValue = ConvertTo-CanonicalValue -Value $Value
    if ($Pretty)
    {
        $json = $canonicalValue | ConvertTo-Json -Depth 64
    }
    else
    {
        $json = $canonicalValue | ConvertTo-Json -Depth 64 -Compress
    }

    return ($json -replace "`r`n", "`n" -replace "`r", "`n")
}

function Get-CanonicalJsonBytes
{
    param(
        [AllowNull()]
        [object]$Value,

        [switch]$Pretty
    )

    $json = ConvertTo-CanonicalJsonText -Value $Value -Pretty:$Pretty
    return Get-Utf8Bytes -Text "$json`n"
}

function Get-OrderedJsonBytes
{
    param(
        [AllowNull()]
        [object]$Value,

        [switch]$Pretty
    )

    if ($Pretty)
    {
        $json = $Value | ConvertTo-Json -Depth 64
    }
    else
    {
        $json = $Value | ConvertTo-Json -Depth 64 -Compress
    }
    $json = $json -replace "`r`n", "`n" -replace "`r", "`n"
    return Get-Utf8Bytes -Text "$json`n"
}

function Write-AtomicBytes
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [byte[]]$Bytes
    )

    $fullPath = [System.IO.Path]::GetFullPath($Path)
    $directory = [System.IO.Path]::GetDirectoryName($fullPath)
    if ([string]::IsNullOrEmpty($directory))
    {
        Throw-SdkToolingError -Code 'SDK_OUTPUT_PATH' -Message "输出路径缺少目录：$Path"
    }

    [System.IO.Directory]::CreateDirectory($directory) | Out-Null
    $temporaryPath = Join-Path $directory ('.' + [System.IO.Path]::GetFileName($fullPath) + '.' + [Guid]::NewGuid().ToString('N') + '.tmp')
    try
    {
        [System.IO.File]::WriteAllBytes($temporaryPath, $Bytes)
        if ((Get-FileSha256Hex -Path $temporaryPath) -ne (Get-Sha256HexFromBytes -Bytes $Bytes))
        {
            Throw-SdkToolingError -Code 'SDK_ATOMIC_WRITE_VERIFY' -Message "临时文件摘要验证失败：$temporaryPath"
        }

        [System.IO.File]::Move($temporaryPath, $fullPath, $true)
    }
    finally
    {
        if (Test-Path -LiteralPath $temporaryPath)
        {
            Remove-Item -LiteralPath $temporaryPath -Force
        }
    }
}

function Test-ByteArrayEqual
{
    param(
        [Parameter(Mandatory = $true)]
        [byte[]]$Left,

        [Parameter(Mandatory = $true)]
        [byte[]]$Right
    )

    if ($Left.Length -ne $Right.Length)
    {
        return $false
    }

    for ($index = 0; $index -lt $Left.Length; $index++)
    {
        if ($Left[$index] -ne $Right[$index])
        {
            return $false
        }
    }

    return $true
}

function Import-SdkCatalog
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $record = Read-SdkJsonFile -Path $Path -RequireUtf8Lf
    $catalog = $record.Data
    Assert-ObjectKeys -Value $catalog `
        -Allowed @('schemaVersion', 'catalogId', 'resolverVersion', 'managedPackagePrefixes', 'capabilities', 'artifacts', 'nodes') `
        -Required @('schemaVersion', 'catalogId', 'resolverVersion', 'managedPackagePrefixes', 'capabilities', 'artifacts', 'nodes') `
        -JsonPath '$'

    Assert-Integer -Value $catalog.schemaVersion -JsonPath '$.schemaVersion' -Minimum 1
    if ([long]$catalog.schemaVersion -ne 1)
    {
        Throw-SdkToolingError -Code 'SDK_CATALOG_SCHEMA' -Message "不支持 catalog schemaVersion：$($catalog.schemaVersion)"
    }

    Assert-NonEmptyString -Value $catalog.catalogId -JsonPath '$.catalogId'
    Assert-StableId -Value $catalog.catalogId -JsonPath '$.catalogId'
    Assert-NonEmptyString -Value $catalog.resolverVersion -JsonPath '$.resolverVersion'
    $managedPackagePrefixes = @(Get-ValidatedStringArray -Value $catalog.managedPackagePrefixes -JsonPath '$.managedPackagePrefixes')

    if ($catalog.capabilities -isnot [System.Collections.IList])
    {
        Throw-SdkToolingError -Code 'SDK_CATALOG_CAPABILITIES' -Message '$.capabilities 必须是数组。'
    }

    $capabilityMap = [ordered]@{}
    $capabilityIndex = 0
    foreach ($capability in $catalog.capabilities)
    {
        if ($capability -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_CATALOG_CAPABILITY' -Message "$.capabilities[$capabilityIndex] 必须是对象。"
        }

        Assert-ObjectKeys -Value $capability -Allowed @('id', 'minProviders', 'maxProviders') -Required @('id', 'minProviders', 'maxProviders') -JsonPath "$.capabilities[$capabilityIndex]"
        Assert-NonEmptyString -Value $capability.id -JsonPath "$.capabilities[$capabilityIndex].id"
        Assert-StableId -Value $capability.id -JsonPath "$.capabilities[$capabilityIndex].id"
        Assert-Integer -Value $capability.minProviders -JsonPath "$.capabilities[$capabilityIndex].minProviders" -Minimum 0
        if ($null -ne $capability.maxProviders)
        {
            Assert-Integer -Value $capability.maxProviders -JsonPath "$.capabilities[$capabilityIndex].maxProviders" -Minimum 0
            if ([long]$capability.maxProviders -lt [long]$capability.minProviders)
            {
                Throw-SdkToolingError -Code 'SDK_CAPABILITY_CARDINALITY' -Message "能力 $($capability.id) 的 maxProviders 小于 minProviders。"
            }
        }

        if ($capabilityMap.Contains($capability.id))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "重复能力 ID：$($capability.id)"
        }

        $capabilityMap[$capability.id] = $capability
        $capabilityIndex++
    }

    if ($catalog.artifacts -isnot [System.Collections.IList])
    {
        Throw-SdkToolingError -Code 'SDK_CATALOG_ARTIFACTS' -Message '$.artifacts 必须是数组。'
    }

    $artifactMap = [ordered]@{}
    $artifactIndex = 0
    foreach ($artifact in $catalog.artifacts)
    {
        if ($artifact -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_CATALOG_ARTIFACT' -Message "$.artifacts[$artifactIndex] 必须是对象。"
        }

        Assert-ObjectKeys -Value $artifact `
            -Allowed @('id', 'version', 'sourceUri', 'fileName', 'length', 'sha256', 'license', 'sourceCommit', 'format', 'restoreRole') `
            -Required @('id', 'version', 'sourceUri', 'fileName', 'length', 'sha256', 'license', 'sourceCommit', 'format', 'restoreRole') `
            -JsonPath "$.artifacts[$artifactIndex]"
        foreach ($field in @('id', 'version', 'sourceUri', 'fileName', 'license', 'sourceCommit', 'format', 'restoreRole'))
        {
            Assert-NonEmptyString -Value $artifact[$field] -JsonPath "$.artifacts[$artifactIndex].$field"
        }

        Assert-StableId -Value $artifact.id -JsonPath "$.artifacts[$artifactIndex].id"
        Assert-Integer -Value $artifact.length -JsonPath "$.artifacts[$artifactIndex].length" -Minimum 1
        Assert-Sha256 -Value $artifact.sha256 -JsonPath "$.artifacts[$artifactIndex].sha256"
        if ($artifact.sourceCommit -cnotmatch '^[0-9a-f]{40}$')
        {
            Throw-SdkToolingError -Code 'SDK_INVALID_COMMIT' -Message "$.artifacts[$artifactIndex].sourceCommit 必须是小写 40 位 Git commit。"
        }

        $sourceUri = $null
        if (-not [Uri]::TryCreate([string]$artifact.sourceUri, [UriKind]::Absolute, [ref]$sourceUri) -or $sourceUri.Scheme -ne 'https')
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_URI' -Message "工件 $($artifact.id) 必须使用绝对 HTTPS URL。"
        }

        if ([System.IO.Path]::GetFileName($artifact.fileName) -cne $artifact.fileName -or $artifact.fileName.IndexOfAny([System.IO.Path]::GetInvalidFileNameChars()) -ge 0)
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_FILENAME' -Message "工件 $($artifact.id) 的 fileName 必须是安全叶文件名。"
        }

        if ($artifact.format -cnotin @('tgz', 'unitypackage'))
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_FORMAT' -Message "工件 $($artifact.id) 的 format 不受支持：$($artifact.format)"
        }

        if ($artifact.restoreRole -cnotin @('manifest-tarball', 'upstream-receipt'))
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_ROLE' -Message "工件 $($artifact.id) 的 restoreRole 不受支持：$($artifact.restoreRole)"
        }

        if ($artifact.restoreRole -eq 'manifest-tarball' -and $artifact.format -ne 'tgz')
        {
            Throw-SdkToolingError -Code 'SDK_ARTIFACT_ROLE' -Message "manifest-tarball 工件必须是 tgz：$($artifact.id)"
        }

        if ($artifactMap.Contains($artifact.id))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "重复工件 ID：$($artifact.id)"
        }

        $artifactMap[$artifact.id] = $artifact
        $artifactIndex++
    }

    if ($catalog.nodes -isnot [System.Collections.IList])
    {
        Throw-SdkToolingError -Code 'SDK_CATALOG_NODES' -Message '$.nodes 必须是数组。'
    }

    $allowedPlatforms = @('android', 'ios', 'windows', 'macos', 'linux', 'webgl')
    $allowedClaimKinds = @('upmPackage', 'assembly', 'maven', 'pod', 'systemFramework')
    $nodeMap = [ordered]@{}
    $nodeIndex = 0
    foreach ($node in $catalog.nodes)
    {
        if ($node -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_CATALOG_NODE' -Message "$.nodes[$nodeIndex] 必须是对象。"
        }

        Assert-ObjectKeys -Value $node `
            -Allowed @('id', 'nodeType', 'capability', 'providerId', 'version', 'platforms', 'dependencies', 'conflicts', 'manifestDependency', 'sourceArtifactId', 'claims', 'composition') `
            -Required @('id', 'nodeType', 'capability', 'providerId', 'version', 'platforms', 'dependencies', 'conflicts', 'manifestDependency', 'sourceArtifactId', 'claims', 'composition') `
            -JsonPath "$.nodes[$nodeIndex]"
        foreach ($field in @('id', 'nodeType', 'version'))
        {
            Assert-NonEmptyString -Value $node[$field] -JsonPath "$.nodes[$nodeIndex].$field"
        }

        Assert-StableId -Value $node.id -JsonPath "$.nodes[$nodeIndex].id"
        if ($node.nodeType -cnotin @('provider', 'package', 'tool'))
        {
            Throw-SdkToolingError -Code 'SDK_NODE_TYPE' -Message "节点 $($node.id) 的 nodeType 不受支持：$($node.nodeType)"
        }

        Assert-NullableString -Value $node.capability -JsonPath "$.nodes[$nodeIndex].capability"
        Assert-NullableString -Value $node.providerId -JsonPath "$.nodes[$nodeIndex].providerId"
        if ($node.nodeType -eq 'provider')
        {
            if ($null -eq $node.capability -or $null -eq $node.providerId)
            {
                Throw-SdkToolingError -Code 'SDK_PROVIDER_FIELDS' -Message "provider 节点必须声明 capability 与 providerId：$($node.id)"
            }

            Assert-StableId -Value $node.capability -JsonPath "$.nodes[$nodeIndex].capability"
            Assert-StableId -Value $node.providerId -JsonPath "$.nodes[$nodeIndex].providerId"
            if (-not $capabilityMap.Contains($node.capability))
            {
                Throw-SdkToolingError -Code 'SDK_UNKNOWN_CAPABILITY' -Message "节点 $($node.id) 引用了未知能力：$($node.capability)"
            }
        }
        elseif ($null -ne $node.capability -or $null -ne $node.providerId)
        {
            Throw-SdkToolingError -Code 'SDK_PROVIDER_FIELDS' -Message "非 provider 节点不得声明 capability/providerId：$($node.id)"
        }

        $platforms = @(Get-ValidatedStringArray -Value $node.platforms -JsonPath "$.nodes[$nodeIndex].platforms")
        foreach ($platform in $platforms)
        {
            if ($platform -cnotin $allowedPlatforms)
            {
                Throw-SdkToolingError -Code 'SDK_PLATFORM' -Message "节点 $($node.id) 包含未知平台：$platform"
            }
        }

        [void](Get-ValidatedStringArray -Value $node.dependencies -JsonPath "$.nodes[$nodeIndex].dependencies" -AllowEmpty)
        [void](Get-ValidatedStringArray -Value $node.conflicts -JsonPath "$.nodes[$nodeIndex].conflicts" -AllowEmpty)
        Assert-NullableString -Value $node.sourceArtifactId -JsonPath "$.nodes[$nodeIndex].sourceArtifactId"

        if ($null -ne $node.manifestDependency)
        {
            if ($node.manifestDependency -isnot [System.Collections.IDictionary])
            {
                Throw-SdkToolingError -Code 'SDK_MANIFEST_DEPENDENCY' -Message "节点 $($node.id) 的 manifestDependency 必须是对象或 null。"
            }

            Assert-ObjectKeys -Value $node.manifestDependency -Allowed @('packageId', 'value') -Required @('packageId', 'value') -JsonPath "$.nodes[$nodeIndex].manifestDependency"
            Assert-NonEmptyString -Value $node.manifestDependency.packageId -JsonPath "$.nodes[$nodeIndex].manifestDependency.packageId"
            Assert-StableId -Value $node.manifestDependency.packageId -JsonPath "$.nodes[$nodeIndex].manifestDependency.packageId"
            Assert-NonEmptyString -Value $node.manifestDependency.value -JsonPath "$.nodes[$nodeIndex].manifestDependency.value"
            if ($node.manifestDependency.value -match '\\')
            {
                Throw-SdkToolingError -Code 'SDK_MANIFEST_DEPENDENCY' -Message "manifest 依赖必须使用正斜杠：$($node.id)"
            }
            $manifestValue = [string]$node.manifestDependency.value
            if ($manifestValue.StartsWith('file:', [System.StringComparison]::Ordinal))
            {
                if ($manifestValue -cnotmatch '^file:\.\./(?:LocalPackages/[a-z0-9.-]+|Library/TGF/SdkCache/official/[A-Za-z0-9._-]+)$')
                {
                    Throw-SdkToolingError -Code 'SDK_MANIFEST_DEPENDENCY' -Message "本地 manifest 依赖越过允许根或路径不规范：$($node.id)"
                }
            }
            elseif ($manifestValue.StartsWith('https://', [System.StringComparison]::Ordinal))
            {
                if ($manifestValue -cnotmatch '^https://[^#]+\.git\?path=[^#]+#[0-9a-f]{40}$')
                {
                    Throw-SdkToolingError -Code 'SDK_FLOATING_GIT_SOURCE' -Message "Git manifest 依赖必须含包路径并锁定到 40 位 commit：$($node.id)"
                }
            }
            elseif ($manifestValue -cnotmatch '^[0-9]+\.[0-9]+\.[0-9]+(?:[-+][0-9A-Za-z.-]+)?$')
            {
                Throw-SdkToolingError -Code 'SDK_MANIFEST_DEPENDENCY' -Message "manifest 依赖值不是固定版本、受控本地路径或 commit-pinned Git：$($node.id)"
            }
        }

        if ($node.claims -isnot [System.Collections.IList])
        {
            Throw-SdkToolingError -Code 'SDK_CLAIMS' -Message "节点 $($node.id) 的 claims 必须是数组。"
        }

        $claimKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        $claimIndex = 0
        foreach ($claim in $node.claims)
        {
            if ($claim -isnot [System.Collections.IDictionary])
            {
                Throw-SdkToolingError -Code 'SDK_CLAIM' -Message "节点 $($node.id) 的 claim[$claimIndex] 必须是对象。"
            }
            Assert-ObjectKeys -Value $claim -Allowed @('kind', 'id', 'version', 'source', 'sha256') -Required @('kind', 'id', 'version', 'source', 'sha256') -JsonPath "$.nodes[$nodeIndex].claims[$claimIndex]"
            foreach ($field in @('kind', 'id', 'version', 'source'))
            {
                Assert-NonEmptyString -Value $claim[$field] -JsonPath "$.nodes[$nodeIndex].claims[$claimIndex].$field"
            }
            if ($claim.kind -cnotin $allowedClaimKinds)
            {
                Throw-SdkToolingError -Code 'SDK_CLAIM_KIND' -Message "节点 $($node.id) 的 claim kind 不受支持：$($claim.kind)"
            }
            Assert-Sha256 -Value $claim.sha256 -JsonPath "$.nodes[$nodeIndex].claims[$claimIndex].sha256" -AllowNull
            $claimKey = "$($claim.kind)`0$($claim.id)"
            if (-not $claimKeys.Add($claimKey))
            {
                Throw-SdkToolingError -Code 'SDK_DUPLICATE_CLAIM' -Message "节点 $($node.id) 重复声明 claim：$($claim.kind)/$($claim.id)"
            }
            $claimIndex++
        }

        if ($null -ne $node.composition)
        {
            if ($node.nodeType -ne 'provider' -or $node.composition -isnot [System.Collections.IDictionary])
            {
                Throw-SdkToolingError -Code 'SDK_COMPOSITION' -Message "只有 provider 节点可声明 composition：$($node.id)"
            }
            Assert-ObjectKeys -Value $node.composition -Allowed @('capability', 'providerId', 'adapterAssembly', 'factoryType') -Required @('capability', 'providerId', 'adapterAssembly', 'factoryType') -JsonPath "$.nodes[$nodeIndex].composition"
            foreach ($field in @('capability', 'providerId', 'adapterAssembly', 'factoryType'))
            {
                Assert-NonEmptyString -Value $node.composition[$field] -JsonPath "$.nodes[$nodeIndex].composition.$field"
            }
            if ($node.composition.capability -cne $node.capability -or $node.composition.providerId -cne $node.providerId)
            {
                Throw-SdkToolingError -Code 'SDK_COMPOSITION' -Message "节点 $($node.id) 的 composition 身份与 provider 不一致。"
            }
        }
        elseif ($node.nodeType -eq 'provider')
        {
            Throw-SdkToolingError -Code 'SDK_COMPOSITION' -Message "provider 节点必须声明 composition：$($node.id)"
        }

        if ($nodeMap.Contains($node.id))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "重复节点 ID：$($node.id)"
        }
        $nodeMap[$node.id] = $node
        $nodeIndex++
    }

    $providerKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($nodeId in $nodeMap.Keys)
    {
        $node = $nodeMap[$nodeId]
        foreach ($dependencyId in $node.dependencies)
        {
            if (-not $nodeMap.Contains($dependencyId))
            {
                Throw-SdkToolingError -Code 'SDK_UNKNOWN_NODE' -Message "节点 $nodeId 引用了未知依赖：$dependencyId"
            }
        }
        foreach ($conflictId in $node.conflicts)
        {
            if (-not $nodeMap.Contains($conflictId))
            {
                Throw-SdkToolingError -Code 'SDK_UNKNOWN_NODE' -Message "节点 $nodeId 引用了未知冲突：$conflictId"
            }
        }
        if ($null -ne $node.sourceArtifactId -and -not $artifactMap.Contains($node.sourceArtifactId))
        {
            Throw-SdkToolingError -Code 'SDK_UNKNOWN_ARTIFACT' -Message "节点 $nodeId 引用了未知工件：$($node.sourceArtifactId)"
        }
        if ($node.nodeType -eq 'provider')
        {
            $providerKey = "$($node.capability)`0$($node.providerId)"
            if (-not $providerKeys.Add($providerKey))
            {
                Throw-SdkToolingError -Code 'SDK_DUPLICATE_PROVIDER' -Message "能力/provider 重复：$($node.capability)/$($node.providerId)"
            }
        }
    }

    $visitState = @{}
    $visit = $null
    $visit = {
        param(
            [string]$NodeId,
            [string[]]$Stack
        )

        if ($visitState.ContainsKey($NodeId))
        {
            if ($visitState[$NodeId] -eq 1)
            {
                $cycle = @($Stack + $NodeId) -join ' -> '
                Throw-SdkToolingError -Code 'SDK_DEPENDENCY_CYCLE' -Message "catalog 存在循环：$cycle"
            }
            return
        }

        $visitState[$NodeId] = 1
        foreach ($dependencyId in @(Get-OrdinalSortedStrings -Value $nodeMap[$NodeId].dependencies))
        {
            & $visit $dependencyId @($Stack + $NodeId)
        }
        $visitState[$NodeId] = 2
    }

    foreach ($nodeId in @(Get-OrdinalSortedStrings -Value $nodeMap.Keys))
    {
        & $visit $nodeId @()
    }

    return [pscustomobject]@{
        Record = $record
        Catalog = $catalog
        CapabilityMap = $capabilityMap
        ArtifactMap = $artifactMap
        NodeMap = $nodeMap
        ManagedPackagePrefixes = $managedPackagePrefixes
    }
}

function Import-SdkSelection
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path
    )

    $record = Read-SdkJsonFile -Path $Path -RequireUtf8Lf
    $selection = $record.Data
    Assert-ObjectKeys -Value $selection -Allowed @('schemaVersion', 'selectionId', 'target', 'selectedNodes', 'configRefs') -Required @('schemaVersion', 'selectionId', 'target', 'selectedNodes', 'configRefs') -JsonPath '$'
    Assert-Integer -Value $selection.schemaVersion -JsonPath '$.schemaVersion' -Minimum 1
    if ([long]$selection.schemaVersion -ne 1)
    {
        Throw-SdkToolingError -Code 'SDK_SELECTION_SCHEMA' -Message "不支持 selection schemaVersion：$($selection.schemaVersion)"
    }
    Assert-NonEmptyString -Value $selection.selectionId -JsonPath '$.selectionId'
    Assert-StableId -Value $selection.selectionId -JsonPath '$.selectionId'
    Assert-NonEmptyString -Value $selection.target -JsonPath '$.target'
    if ($selection.target -cnotin @('any', 'android', 'ios', 'windows', 'macos', 'linux', 'webgl'))
    {
        Throw-SdkToolingError -Code 'SDK_PLATFORM' -Message "selection target 不受支持：$($selection.target)"
    }
    $selectedNodes = @(Get-ValidatedStringArray -Value $selection.selectedNodes -JsonPath '$.selectedNodes' -AllowEmpty)
    foreach ($nodeId in $selectedNodes)
    {
        Assert-StableId -Value $nodeId -JsonPath '$.selectedNodes'
    }
    if ($selection.configRefs -isnot [System.Collections.IDictionary])
    {
        Throw-SdkToolingError -Code 'SDK_CONFIG_REFS' -Message '$.configRefs 必须是对象。'
    }
    foreach ($key in $selection.configRefs.Keys)
    {
        Assert-StableId -Value ([string]$key) -JsonPath '$.configRefs'
        Assert-NonEmptyString -Value $selection.configRefs[$key] -JsonPath "$.configRefs.$key"
        if ($key -cnotin $selectedNodes)
        {
            Throw-SdkToolingError -Code 'SDK_CONFIG_REFS' -Message "configRefs 引用了未选择节点：$key"
        }
    }
    if ($selectedNodes.Count -gt 0 -and $selection.target -eq 'any')
    {
        Throw-SdkToolingError -Code 'SDK_PLATFORM' -Message '非空 selection 必须声明具体 target。'
    }

    return [pscustomobject]@{
        Record = $record
        Selection = $selection
        SelectedNodes = $selectedNodes
    }
}

function Get-LockGraphPayload
{
    param(
        [Parameter(Mandatory = $true)]
        [System.Collections.IDictionary]$Lock
    )

    return [ordered]@{
        artifacts = $Lock.artifacts
        composition = $Lock.composition
        manifestDependencies = $Lock.manifestDependencies
        nodes = $Lock.nodes
        resolverVersion = $Lock.resolverVersion
        schemaVersion = $Lock.schemaVersion
        selectionId = $Lock.selectionId
        target = $Lock.target
    }
}

function Resolve-SdkGraph
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$CatalogPath,

        [Parameter(Mandatory = $true)]
        [string]$SelectionPath
    )

    $catalogInfo = Import-SdkCatalog -Path $CatalogPath
    $selectionInfo = Import-SdkSelection -Path $SelectionPath
    $selection = $selectionInfo.Selection
    $target = [string]$selection.target

    $providerCounts = @{}
    foreach ($capabilityId in $catalogInfo.CapabilityMap.Keys)
    {
        $providerCounts[$capabilityId] = 0
    }

    foreach ($rootId in $selectionInfo.SelectedNodes)
    {
        if (-not $catalogInfo.NodeMap.Contains($rootId))
        {
            Throw-SdkToolingError -Code 'SDK_UNKNOWN_NODE' -Message "selection 引用了未知节点：$rootId"
        }
        $rootNode = $catalogInfo.NodeMap[$rootId]
        if ($rootNode.nodeType -ne 'provider')
        {
            Throw-SdkToolingError -Code 'SDK_SELECTION_ROOT' -Message "selection 只能直接选择 provider 节点：$rootId"
        }
        $providerCounts[$rootNode.capability] = [long]$providerCounts[$rootNode.capability] + 1
    }

    foreach ($capabilityId in $catalogInfo.CapabilityMap.Keys)
    {
        $rule = $catalogInfo.CapabilityMap[$capabilityId]
        $count = [long]$providerCounts[$capabilityId]
        if ($count -lt [long]$rule.minProviders -or ($null -ne $rule.maxProviders -and $count -gt [long]$rule.maxProviders))
        {
            Throw-SdkToolingError -Code 'SDK_CAPABILITY_CARDINALITY' -Message "能力 $capabilityId 的 provider 数量 $count 不符合 [$($rule.minProviders),$($rule.maxProviders)]。"
        }
    }

    $closure = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $requiredBy = @{}
    foreach ($rootId in @(Get-OrdinalSortedStrings -Value $selectionInfo.SelectedNodes))
    {
        $stack = [System.Collections.Generic.Stack[string]]::new()
        $stack.Push($rootId)
        while ($stack.Count -gt 0)
        {
            $nodeId = $stack.Pop()
            $node = $catalogInfo.NodeMap[$nodeId]
            if ($target -cnotin @($node.platforms))
            {
                Throw-SdkToolingError -Code 'SDK_PLATFORM_CONFLICT' -Message "节点 $nodeId 不支持 selection target：$target"
            }
            [void]$closure.Add($nodeId)
            if (-not $requiredBy.ContainsKey($nodeId))
            {
                $requiredBy[$nodeId] = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
            }
            if (-not $requiredBy[$nodeId].Add($rootId))
            {
                continue
            }
            foreach ($dependencyId in @(Get-OrdinalSortedStrings -Value $node.dependencies -Descending))
            {
                $stack.Push($dependencyId)
            }
        }
    }

    foreach ($nodeId in $closure)
    {
        foreach ($conflictId in $catalogInfo.NodeMap[$nodeId].conflicts)
        {
            if ($closure.Contains($conflictId))
            {
                Throw-SdkToolingError -Code 'SDK_NODE_CONFLICT' -Message "选择图包含互斥节点：$nodeId / $conflictId"
            }
        }
    }

    $claimOwners = @{}
    $manifestMap = @{}
    $artifactIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    foreach ($nodeId in @(Get-OrdinalSortedStrings -Value $closure))
    {
        $node = $catalogInfo.NodeMap[$nodeId]
        foreach ($claim in $node.claims)
        {
            $claimKey = "$($claim.kind)`0$($claim.id)"
            $signature = "$($claim.version)`0$($claim.source)`0$($claim.sha256)"
            if ($claimOwners.ContainsKey($claimKey) -and $claimOwners[$claimKey].Signature -cne $signature)
            {
                Throw-SdkToolingError -Code 'SDK_VERSION_CONFLICT' -Message "claim $($claim.kind)/$($claim.id) 在 $($claimOwners[$claimKey].NodeId) 与 $nodeId 之间存在版本、来源或摘要冲突。"
            }
            if (-not $claimOwners.ContainsKey($claimKey))
            {
                $claimOwners[$claimKey] = [pscustomobject]@{ Signature = $signature; NodeId = $nodeId }
            }
        }

        if ($null -ne $node.manifestDependency)
        {
            $packageId = [string]$node.manifestDependency.packageId
            $value = [string]$node.manifestDependency.value
            if ($manifestMap.ContainsKey($packageId) -and $manifestMap[$packageId].Value -cne $value)
            {
                Throw-SdkToolingError -Code 'SDK_VERSION_CONFLICT' -Message "UPM 包 $packageId 存在不同 manifest 来源。"
            }
            if (-not $manifestMap.ContainsKey($packageId))
            {
                $manifestMap[$packageId] = [pscustomobject]@{
                    Value = $value
                    RequiredBy = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
                }
            }
            foreach ($rootId in $requiredBy[$nodeId])
            {
                [void]$manifestMap[$packageId].RequiredBy.Add($rootId)
            }
        }

        if ($null -ne $node.sourceArtifactId)
        {
            [void]$artifactIds.Add([string]$node.sourceArtifactId)
        }
    }

    $lockedNodes = [System.Collections.Generic.List[object]]::new()
    foreach ($nodeId in @(Get-OrdinalSortedStrings -Value $closure))
    {
        $node = $catalogInfo.NodeMap[$nodeId]
        $claims = [System.Collections.Generic.List[object]]::new()
        foreach ($claim in @(Get-OrdinalSortedClaims -Claims $node.claims))
        {
            $claims.Add([ordered]@{
                id = [string]$claim.id
                kind = [string]$claim.kind
                sha256 = $claim.sha256
                source = [string]$claim.source
                version = [string]$claim.version
            })
        }
        $lockedNodes.Add([ordered]@{
            capability = $node.capability
            claims = $claims.ToArray()
            conflicts = @(Get-OrdinalSortedStrings -Value $node.conflicts)
            dependencies = @(Get-OrdinalSortedStrings -Value @($node.dependencies | Where-Object { $closure.Contains($_) }))
            id = [string]$node.id
            nodeType = [string]$node.nodeType
            platforms = @(Get-OrdinalSortedStrings -Value $node.platforms)
            providerId = $node.providerId
            requiredBy = @(Get-OrdinalSortedStrings -Value $requiredBy[$nodeId])
            sourceArtifactId = $node.sourceArtifactId
            version = [string]$node.version
        })
    }

    $lockedManifestDependencies = [System.Collections.Generic.List[object]]::new()
    foreach ($packageId in @(Get-OrdinalSortedStrings -Value $manifestMap.Keys))
    {
        $lockedManifestDependencies.Add([ordered]@{
            packageId = $packageId
            requiredBy = @(Get-OrdinalSortedStrings -Value $manifestMap[$packageId].RequiredBy)
            value = [string]$manifestMap[$packageId].Value
        })
    }

    $lockedArtifacts = [System.Collections.Generic.List[object]]::new()
    foreach ($artifactId in @(Get-OrdinalSortedStrings -Value $artifactIds))
    {
        $artifact = $catalogInfo.ArtifactMap[$artifactId]
        $lockedArtifacts.Add([ordered]@{
            fileName = [string]$artifact.fileName
            format = [string]$artifact.format
            id = [string]$artifact.id
            length = [long]$artifact.length
            license = [string]$artifact.license
            restoreRole = [string]$artifact.restoreRole
            sha256 = [string]$artifact.sha256
            sourceCommit = [string]$artifact.sourceCommit
            sourceUri = [string]$artifact.sourceUri
            version = [string]$artifact.version
        })
    }

    $composition = [System.Collections.Generic.List[object]]::new()
    foreach ($rootId in @(Get-OrdinalSortedStrings -Value $selectionInfo.SelectedNodes))
    {
        $node = $catalogInfo.NodeMap[$rootId]
        $composition.Add([ordered]@{
            adapterAssembly = [string]$node.composition.adapterAssembly
            capability = [string]$node.composition.capability
            factoryType = [string]$node.composition.factoryType
            nodeId = [string]$node.id
            providerId = [string]$node.composition.providerId
        })
    }

    $lock = [ordered]@{
        artifacts = $lockedArtifacts.ToArray()
        catalogId = [string]$catalogInfo.Catalog.catalogId
        catalogSha256 = [string]$catalogInfo.Record.Sha256
        composition = $composition.ToArray()
        manifestDependencies = $lockedManifestDependencies.ToArray()
        nodes = $lockedNodes.ToArray()
        resolverVersion = [string]$catalogInfo.Catalog.resolverVersion
        schemaVersion = 1
        sdkGraphSha256 = ''
        selectionId = [string]$selection.selectionId
        selectionSha256 = [string]$selectionInfo.Record.Sha256
        target = $target
    }
    $graphBytes = Get-CanonicalJsonBytes -Value (Get-LockGraphPayload -Lock $lock)
    $lock.sdkGraphSha256 = Get-Sha256HexFromBytes -Bytes $graphBytes
    $lockBytes = Get-CanonicalJsonBytes -Value $lock

    return [pscustomobject]@{
        CatalogInfo = $catalogInfo
        SelectionInfo = $selectionInfo
        Lock = $lock
        Bytes = $lockBytes
        Sha256 = Get-Sha256HexFromBytes -Bytes $lockBytes
        SdkGraphSha256 = [string]$lock.sdkGraphSha256
    }
}

function Import-SdkLock
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [string]$CatalogPath
    )

    $record = Read-SdkJsonFile -Path $Path -RequireUtf8Lf
    $lock = $record.Data
    Assert-ObjectKeys -Value $lock `
        -Allowed @('schemaVersion', 'resolverVersion', 'catalogId', 'catalogSha256', 'selectionId', 'selectionSha256', 'target', 'sdkGraphSha256', 'nodes', 'manifestDependencies', 'artifacts', 'composition') `
        -Required @('schemaVersion', 'resolverVersion', 'catalogId', 'catalogSha256', 'selectionId', 'selectionSha256', 'target', 'sdkGraphSha256', 'nodes', 'manifestDependencies', 'artifacts', 'composition') `
        -JsonPath '$'
    Assert-Integer -Value $lock.schemaVersion -JsonPath '$.schemaVersion' -Minimum 1
    if ([long]$lock.schemaVersion -ne 1)
    {
        Throw-SdkToolingError -Code 'SDK_LOCK_SCHEMA' -Message "不支持 lock schemaVersion：$($lock.schemaVersion)"
    }
    foreach ($field in @('resolverVersion', 'catalogId', 'selectionId', 'target'))
    {
        Assert-NonEmptyString -Value $lock[$field] -JsonPath "`$.$field"
    }
    foreach ($field in @('catalogSha256', 'selectionSha256', 'sdkGraphSha256'))
    {
        Assert-Sha256 -Value $lock[$field] -JsonPath "`$.$field"
    }
    foreach ($field in @('nodes', 'manifestDependencies', 'artifacts', 'composition'))
    {
        if ($lock[$field] -isnot [System.Collections.IList])
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_ARRAY' -Message "`$.$field 必须是数组。"
        }
    }

    if ($lock.target -cnotin @('any', 'android', 'ios', 'windows', 'macos', 'linux', 'webgl'))
    {
        Throw-SdkToolingError -Code 'SDK_PLATFORM' -Message "lock target 不受支持：$($lock.target)"
    }

    $nodeIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $lockNodeMap = [ordered]@{}
    $nodeIndex = 0
    foreach ($node in $lock.nodes)
    {
        if ($node -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_NODE' -Message "$.nodes[$nodeIndex] 必须是对象。"
        }
        Assert-ObjectKeys -Value $node -Allowed @('capability', 'claims', 'conflicts', 'dependencies', 'id', 'nodeType', 'platforms', 'providerId', 'requiredBy', 'sourceArtifactId', 'version') -Required @('capability', 'claims', 'conflicts', 'dependencies', 'id', 'nodeType', 'platforms', 'providerId', 'requiredBy', 'sourceArtifactId', 'version') -JsonPath "$.nodes[$nodeIndex]"
        foreach ($field in @('id', 'nodeType', 'version'))
        {
            Assert-NonEmptyString -Value $node[$field] -JsonPath "$.nodes[$nodeIndex].$field"
        }
        Assert-StableId -Value $node.id -JsonPath "$.nodes[$nodeIndex].id"
        Assert-NullableString -Value $node.capability -JsonPath "$.nodes[$nodeIndex].capability"
        Assert-NullableString -Value $node.providerId -JsonPath "$.nodes[$nodeIndex].providerId"
        Assert-NullableString -Value $node.sourceArtifactId -JsonPath "$.nodes[$nodeIndex].sourceArtifactId"
        if ($node.nodeType -cnotin @('provider', 'package', 'tool'))
        {
            Throw-SdkToolingError -Code 'SDK_NODE_TYPE' -Message "lock 节点类型不受支持：$($node.nodeType)"
        }
        if (-not $nodeIds.Add([string]$node.id))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "lock 重复节点：$($node.id)"
        }
        [void](Get-ValidatedStringArray -Value $node.conflicts -JsonPath "$.nodes[$nodeIndex].conflicts" -AllowEmpty)
        [void](Get-ValidatedStringArray -Value $node.dependencies -JsonPath "$.nodes[$nodeIndex].dependencies" -AllowEmpty)
        $platforms = @(Get-ValidatedStringArray -Value $node.platforms -JsonPath "$.nodes[$nodeIndex].platforms")
        [void](Get-ValidatedStringArray -Value $node.requiredBy -JsonPath "$.nodes[$nodeIndex].requiredBy")
        if ($lock.target -eq 'any' -or $lock.target -cnotin $platforms)
        {
            Throw-SdkToolingError -Code 'SDK_PLATFORM_CONFLICT' -Message "lock 节点 $($node.id) 不支持 target：$($lock.target)"
        }
        if ($node.claims -isnot [System.Collections.IList])
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_NODE' -Message "$.nodes[$nodeIndex].claims 必须是数组。"
        }
        $claimKeys = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        $claimIndex = 0
        foreach ($claim in $node.claims)
        {
            if ($claim -isnot [System.Collections.IDictionary])
            {
                Throw-SdkToolingError -Code 'SDK_CLAIM' -Message "$.nodes[$nodeIndex].claims[$claimIndex] 必须是对象。"
            }
            Assert-ObjectKeys -Value $claim -Allowed @('id', 'kind', 'sha256', 'source', 'version') -Required @('id', 'kind', 'sha256', 'source', 'version') -JsonPath "$.nodes[$nodeIndex].claims[$claimIndex]"
            foreach ($field in @('id', 'kind', 'source', 'version'))
            {
                Assert-NonEmptyString -Value $claim[$field] -JsonPath "$.nodes[$nodeIndex].claims[$claimIndex].$field"
            }
            if ($claim.kind -cnotin @('upmPackage', 'assembly', 'maven', 'pod', 'systemFramework'))
            {
                Throw-SdkToolingError -Code 'SDK_CLAIM_KIND' -Message "lock claim kind 不受支持：$($claim.kind)"
            }
            Assert-Sha256 -Value $claim.sha256 -JsonPath "$.nodes[$nodeIndex].claims[$claimIndex].sha256" -AllowNull
            if (-not $claimKeys.Add("$($claim.kind)`0$($claim.id)"))
            {
                Throw-SdkToolingError -Code 'SDK_DUPLICATE_CLAIM' -Message "lock 节点 $($node.id) 重复 claim：$($claim.kind)/$($claim.id)"
            }
            $claimIndex++
        }
        $lockNodeMap[$node.id] = $node
        $nodeIndex++
    }
    foreach ($node in $lock.nodes)
    {
        foreach ($dependencyId in $node.dependencies)
        {
            if (-not $lockNodeMap.Contains($dependencyId))
            {
                Throw-SdkToolingError -Code 'SDK_LOCK_CLOSURE' -Message "lock 节点 $($node.id) 缺少依赖：$dependencyId"
            }
        }
    }

    $manifestIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $lockManifestMap = [ordered]@{}
    $manifestIndex = 0
    foreach ($dependency in $lock.manifestDependencies)
    {
        if ($dependency -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_MANIFEST' -Message "$.manifestDependencies[$manifestIndex] 必须是对象。"
        }
        Assert-ObjectKeys -Value $dependency -Allowed @('packageId', 'requiredBy', 'value') -Required @('packageId', 'requiredBy', 'value') -JsonPath "$.manifestDependencies[$manifestIndex]"
        Assert-NonEmptyString -Value $dependency.packageId -JsonPath "$.manifestDependencies[$manifestIndex].packageId"
        Assert-NonEmptyString -Value $dependency.value -JsonPath "$.manifestDependencies[$manifestIndex].value"
        [void](Get-ValidatedStringArray -Value $dependency.requiredBy -JsonPath "$.manifestDependencies[$manifestIndex].requiredBy")
        if (-not $manifestIds.Add([string]$dependency.packageId))
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_MANIFEST' -Message "lock manifest dependency 重复：$($dependency.packageId)"
        }
        $lockManifestMap[$dependency.packageId] = $dependency
        $manifestIndex++
    }

    $artifactIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $lockArtifactMap = [ordered]@{}
    $artifactIndex = 0
    foreach ($artifact in $lock.artifacts)
    {
        if ($artifact -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_ARTIFACT' -Message "$.artifacts[$artifactIndex] 必须是对象。"
        }
        Assert-ObjectKeys -Value $artifact -Allowed @('fileName', 'format', 'id', 'length', 'license', 'restoreRole', 'sha256', 'sourceCommit', 'sourceUri', 'version') -Required @('fileName', 'format', 'id', 'length', 'license', 'restoreRole', 'sha256', 'sourceCommit', 'sourceUri', 'version') -JsonPath "$.artifacts[$artifactIndex]"
        foreach ($field in @('fileName', 'format', 'id', 'license', 'restoreRole', 'sourceCommit', 'sourceUri', 'version'))
        {
            Assert-NonEmptyString -Value $artifact[$field] -JsonPath "$.artifacts[$artifactIndex].$field"
        }
        Assert-Integer -Value $artifact.length -JsonPath "$.artifacts[$artifactIndex].length" -Minimum 1
        Assert-Sha256 -Value $artifact.sha256 -JsonPath "$.artifacts[$artifactIndex].sha256"
        if (-not $artifactIds.Add([string]$artifact.id))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "lock 重复工件：$($artifact.id)"
        }
        $lockArtifactMap[$artifact.id] = $artifact
        $artifactIndex++
    }

    $compositionIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
    $compositionIndex = 0
    foreach ($compositionEntry in $lock.composition)
    {
        if ($compositionEntry -isnot [System.Collections.IDictionary])
        {
            Throw-SdkToolingError -Code 'SDK_COMPOSITION' -Message "$.composition[$compositionIndex] 必须是对象。"
        }
        Assert-ObjectKeys -Value $compositionEntry -Allowed @('adapterAssembly', 'capability', 'factoryType', 'nodeId', 'providerId') -Required @('adapterAssembly', 'capability', 'factoryType', 'nodeId', 'providerId') -JsonPath "$.composition[$compositionIndex]"
        foreach ($field in @('adapterAssembly', 'capability', 'factoryType', 'nodeId', 'providerId'))
        {
            Assert-NonEmptyString -Value $compositionEntry[$field] -JsonPath "$.composition[$compositionIndex].$field"
        }
        if (-not $compositionIds.Add([string]$compositionEntry.nodeId))
        {
            Throw-SdkToolingError -Code 'SDK_DUPLICATE_ID' -Message "lock 重复 composition 节点：$($compositionEntry.nodeId)"
        }
        if (-not $lockNodeMap.Contains($compositionEntry.nodeId) -or $lockNodeMap[$compositionEntry.nodeId].nodeType -ne 'provider')
        {
            Throw-SdkToolingError -Code 'SDK_COMPOSITION' -Message "composition 引用了非 provider lock 节点：$($compositionEntry.nodeId)"
        }
        $compositionIndex++
    }
    if ($lock.nodes.Count -gt 0 -and $lock.composition.Count -eq 0)
    {
        Throw-SdkToolingError -Code 'SDK_COMPOSITION' -Message '非空 lock 缺少 composition 根。'
    }

    $canonicalBytes = Get-CanonicalJsonBytes -Value $lock
    if (-not (Test-ByteArrayEqual -Left $canonicalBytes -Right $record.Bytes))
    {
        Throw-SdkToolingError -Code 'SDK_LOCK_NOT_CANONICAL' -Message "lock 不是规范化 UTF-8/LF/排序 JSON：$($record.Path)"
    }

    $actualGraphSha256 = Get-Sha256HexFromBytes -Bytes (Get-CanonicalJsonBytes -Value (Get-LockGraphPayload -Lock $lock))
    if ($actualGraphSha256 -cne $lock.sdkGraphSha256)
    {
        Throw-SdkToolingError -Code 'SDK_GRAPH_HASH_DRIFT' -Message "lock 的 sdkGraphSha256 不匹配；期望 $($lock.sdkGraphSha256)，实际 $actualGraphSha256。"
    }

    $catalogInfo = $null
    if (-not [string]::IsNullOrWhiteSpace($CatalogPath))
    {
        $catalogInfo = Import-SdkCatalog -Path $CatalogPath
        if ($catalogInfo.Record.Sha256 -cne $lock.catalogSha256 -or $catalogInfo.Catalog.catalogId -cne $lock.catalogId -or $catalogInfo.Catalog.resolverVersion -cne $lock.resolverVersion)
        {
            Throw-SdkToolingError -Code 'SDK_CATALOG_HASH_DRIFT' -Message 'lock 与当前 catalog 的身份不一致。'
        }

        foreach ($nodeId in $lockNodeMap.Keys)
        {
            if (-not $catalogInfo.NodeMap.Contains($nodeId))
            {
                Throw-SdkToolingError -Code 'SDK_LOCK_CATALOG_MISMATCH' -Message "lock 包含 catalog 未声明节点：$nodeId"
            }
            $catalogNode = $catalogInfo.NodeMap[$nodeId]
            $expectedClaims = [System.Collections.Generic.List[object]]::new()
            foreach ($claim in @(Get-OrdinalSortedClaims -Claims $catalogNode.claims))
            {
                $expectedClaims.Add([ordered]@{ id = [string]$claim.id; kind = [string]$claim.kind; sha256 = $claim.sha256; source = [string]$claim.source; version = [string]$claim.version })
            }
            $actualNode = $lockNodeMap[$nodeId]
            $expectedNodeWithoutReasons = [ordered]@{
                capability = $catalogNode.capability
                claims = $expectedClaims.ToArray()
                conflicts = @(Get-OrdinalSortedStrings -Value $catalogNode.conflicts)
                dependencies = @(Get-OrdinalSortedStrings -Value $catalogNode.dependencies)
                id = [string]$catalogNode.id
                nodeType = [string]$catalogNode.nodeType
                platforms = @(Get-OrdinalSortedStrings -Value $catalogNode.platforms)
                providerId = $catalogNode.providerId
                sourceArtifactId = $catalogNode.sourceArtifactId
                version = [string]$catalogNode.version
            }
            $actualNodeWithoutReasons = [ordered]@{
                capability = $actualNode.capability
                claims = $actualNode.claims
                conflicts = $actualNode.conflicts
                dependencies = $actualNode.dependencies
                id = [string]$actualNode.id
                nodeType = [string]$actualNode.nodeType
                platforms = $actualNode.platforms
                providerId = $actualNode.providerId
                sourceArtifactId = $actualNode.sourceArtifactId
                version = [string]$actualNode.version
            }
            if ((ConvertTo-CanonicalJsonText -Value $expectedNodeWithoutReasons) -cne (ConvertTo-CanonicalJsonText -Value $actualNodeWithoutReasons))
            {
                Throw-SdkToolingError -Code 'SDK_LOCK_CATALOG_MISMATCH' -Message "lock 节点与 catalog 不一致：$nodeId"
            }
        }

        $expectedReasons = @{}
        $providerCounts = @{}
        foreach ($capabilityId in $catalogInfo.CapabilityMap.Keys)
        {
            $providerCounts[$capabilityId] = 0
        }
        foreach ($compositionEntry in $lock.composition)
        {
            $rootId = [string]$compositionEntry.nodeId
            if (-not $catalogInfo.NodeMap.Contains($rootId))
            {
                Throw-SdkToolingError -Code 'SDK_LOCK_CATALOG_MISMATCH' -Message "composition 根不在 catalog：$rootId"
            }
            $rootNode = $catalogInfo.NodeMap[$rootId]
            $expectedComposition = [ordered]@{
                adapterAssembly = [string]$rootNode.composition.adapterAssembly
                capability = [string]$rootNode.composition.capability
                factoryType = [string]$rootNode.composition.factoryType
                nodeId = $rootId
                providerId = [string]$rootNode.composition.providerId
            }
            if ((ConvertTo-CanonicalJsonText -Value $expectedComposition) -cne (ConvertTo-CanonicalJsonText -Value $compositionEntry))
            {
                Throw-SdkToolingError -Code 'SDK_LOCK_CATALOG_MISMATCH' -Message "composition 与 catalog 不一致：$rootId"
            }
            $providerCounts[$rootNode.capability] = [long]$providerCounts[$rootNode.capability] + 1
            $stack = [System.Collections.Generic.Stack[string]]::new()
            $stack.Push($rootId)
            while ($stack.Count -gt 0)
            {
                $reachableId = $stack.Pop()
                $reachableNode = $catalogInfo.NodeMap[$reachableId]
                if ($lock.target -cnotin @($reachableNode.platforms))
                {
                    Throw-SdkToolingError -Code 'SDK_PLATFORM_CONFLICT' -Message "节点 $reachableId 不支持 lock target：$($lock.target)"
                }
                if (-not $lockNodeMap.Contains($reachableId))
                {
                    Throw-SdkToolingError -Code 'SDK_LOCK_CLOSURE' -Message "lock 缺少 composition 闭包节点：$reachableId"
                }
                if (-not $expectedReasons.ContainsKey($reachableId))
                {
                    $expectedReasons[$reachableId] = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
                }
                if ($expectedReasons[$reachableId].Add($rootId))
                {
                    foreach ($dependencyId in @(Get-OrdinalSortedStrings -Value $reachableNode.dependencies -Descending))
                    {
                        $stack.Push($dependencyId)
                    }
                }
            }
        }
        foreach ($capabilityId in $catalogInfo.CapabilityMap.Keys)
        {
            $rule = $catalogInfo.CapabilityMap[$capabilityId]
            $count = [long]$providerCounts[$capabilityId]
            if ($count -lt [long]$rule.minProviders -or ($null -ne $rule.maxProviders -and $count -gt [long]$rule.maxProviders))
            {
                Throw-SdkToolingError -Code 'SDK_CAPABILITY_CARDINALITY' -Message "lock 能力 $capabilityId 的 provider 数量不合法。"
            }
        }
        if ($expectedReasons.Count -ne $lockNodeMap.Count)
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_CLOSURE' -Message 'lock 包含不可由 composition 根到达的节点。'
        }
        foreach ($nodeId in $lockNodeMap.Keys)
        {
            $expectedRequiredBy = @(Get-OrdinalSortedStrings -Value $expectedReasons[$nodeId])
            if (($expectedRequiredBy -join "`0") -cne (@($lockNodeMap[$nodeId].requiredBy) -join "`0"))
            {
                Throw-SdkToolingError -Code 'SDK_LOCK_CLOSURE' -Message "lock 节点 requiredBy 不正确：$nodeId"
            }
            foreach ($conflictId in $catalogInfo.NodeMap[$nodeId].conflicts)
            {
                if ($lockNodeMap.Contains($conflictId))
                {
                    Throw-SdkToolingError -Code 'SDK_NODE_CONFLICT' -Message "lock 包含互斥节点：$nodeId / $conflictId"
                }
            }
        }

        $expectedManifestMap = @{}
        $expectedArtifactIds = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal)
        foreach ($nodeId in $lockNodeMap.Keys)
        {
            $catalogNode = $catalogInfo.NodeMap[$nodeId]
            if ($null -ne $catalogNode.manifestDependency)
            {
                $packageId = [string]$catalogNode.manifestDependency.packageId
                if (-not $expectedManifestMap.ContainsKey($packageId))
                {
                    $expectedManifestMap[$packageId] = [pscustomobject]@{ Value = [string]$catalogNode.manifestDependency.value; RequiredBy = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::Ordinal) }
                }
                elseif ($expectedManifestMap[$packageId].Value -cne [string]$catalogNode.manifestDependency.value)
                {
                    Throw-SdkToolingError -Code 'SDK_VERSION_CONFLICT' -Message "catalog 闭包中的 UPM 包来源冲突：$packageId"
                }
                foreach ($rootId in $expectedReasons[$nodeId])
                {
                    [void]$expectedManifestMap[$packageId].RequiredBy.Add($rootId)
                }
            }
            if ($null -ne $catalogNode.sourceArtifactId)
            {
                [void]$expectedArtifactIds.Add([string]$catalogNode.sourceArtifactId)
            }
        }
        $expectedManifest = [System.Collections.Generic.List[object]]::new()
        foreach ($packageId in @(Get-OrdinalSortedStrings -Value $expectedManifestMap.Keys))
        {
            $expectedManifest.Add([ordered]@{ packageId = $packageId; requiredBy = @(Get-OrdinalSortedStrings -Value $expectedManifestMap[$packageId].RequiredBy); value = [string]$expectedManifestMap[$packageId].Value })
        }
        if ((ConvertTo-CanonicalJsonText -Value $expectedManifest.ToArray()) -cne (ConvertTo-CanonicalJsonText -Value $lock.manifestDependencies))
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_CATALOG_MISMATCH' -Message 'lock manifestDependencies 与 catalog 闭包不一致。'
        }
        $expectedArtifacts = [System.Collections.Generic.List[object]]::new()
        foreach ($artifactId in @(Get-OrdinalSortedStrings -Value $expectedArtifactIds))
        {
            $artifact = $catalogInfo.ArtifactMap[$artifactId]
            $expectedArtifacts.Add([ordered]@{ fileName = [string]$artifact.fileName; format = [string]$artifact.format; id = [string]$artifact.id; length = [long]$artifact.length; license = [string]$artifact.license; restoreRole = [string]$artifact.restoreRole; sha256 = [string]$artifact.sha256; sourceCommit = [string]$artifact.sourceCommit; sourceUri = [string]$artifact.sourceUri; version = [string]$artifact.version })
        }
        if ((ConvertTo-CanonicalJsonText -Value $expectedArtifacts.ToArray()) -cne (ConvertTo-CanonicalJsonText -Value $lock.artifacts))
        {
            Throw-SdkToolingError -Code 'SDK_LOCK_CATALOG_MISMATCH' -Message 'lock artifacts 与 catalog 闭包不一致。'
        }
    }

    return [pscustomobject]@{
        Record = $record
        Lock = $lock
        CatalogInfo = $catalogInfo
    }
}

function Get-SafeChildPath
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$LeafName
    )

    if ([System.IO.Path]::GetFileName($LeafName) -cne $LeafName -or $LeafName.IndexOfAny([System.IO.Path]::GetInvalidFileNameChars()) -ge 0)
    {
        Throw-SdkToolingError -Code 'SDK_PATH_ESCAPE' -Message "不安全的叶文件名：$LeafName"
    }

    $rootFullPath = [System.IO.Path]::GetFullPath($RootPath).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    $childFullPath = [System.IO.Path]::GetFullPath((Join-Path $rootFullPath $LeafName))
    $requiredPrefix = $rootFullPath + [System.IO.Path]::DirectorySeparatorChar
    if (-not $childFullPath.StartsWith($requiredPrefix, [System.StringComparison]::OrdinalIgnoreCase))
    {
        Throw-SdkToolingError -Code 'SDK_PATH_ESCAPE' -Message "目标路径逃逸缓存根：$childFullPath"
    }

    return $childFullPath
}

function Test-ArtifactFile
{
    param(
        [Parameter(Mandatory = $true)]
        [string]$Path,

        [Parameter(Mandatory = $true)]
        [long]$ExpectedLength,

        [Parameter(Mandatory = $true)]
        [string]$ExpectedSha256
    )

    if (-not (Test-Path -LiteralPath $Path -PathType Leaf))
    {
        return [pscustomobject]@{ Exists = $false; Matches = $false; Length = $null; Sha256 = $null }
    }

    $item = Get-Item -LiteralPath $Path
    $actualSha256 = Get-FileSha256Hex -Path $Path
    return [pscustomobject]@{
        Exists = $true
        Matches = ($item.Length -eq $ExpectedLength -and $actualSha256 -ceq $ExpectedSha256)
        Length = [long]$item.Length
        Sha256 = $actualSha256
    }
}

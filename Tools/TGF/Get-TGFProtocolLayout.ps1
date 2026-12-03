[CmdletBinding()]
param(
    [string]$ServerRoot,
    [string]$GoOutputDirectory,
    [string]$GoManifestOutput
)

$ErrorActionPreference = 'Stop'
$repositoryRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..\..'))
$referenceRoot = Join-Path $repositoryRoot 'Server\TGFReference'
if (!$ServerRoot) {
    $ServerRoot = $referenceRoot
}
$ServerRoot = (Resolve-Path -LiteralPath $ServerRoot).Path
$product = $ServerRoot -ne $referenceRoot
$protocol = Join-Path $ServerRoot 'protocol'
$source = Get-Content -LiteralPath (Join-Path $protocol 'manifest.source.json') -Raw | ConvertFrom-Json -AsHashtable
$moduleLine = Select-String -LiteralPath (Join-Path $ServerRoot 'go.mod') -Pattern '^module\s+(\S+)\s*$'
if (!$moduleLine) { throw "go.mod 中缺少模块路径：$ServerRoot" }
$moduleName = $moduleLine.Matches.Groups[1].Value
$schemaRoot = Join-Path $protocol 'schema'
$files = foreach ($relative in $source.schema.files) {
    if ($relative -cnotmatch '^schema/([a-z][a-z0-9]*(?:_[a-z0-9]+)*)\.proto$') {
        throw "schema.files 必须使用 schema 目录下的协议文件名：$relative"
    }
    $stem = $Matches[1]
    $name = "$stem.proto"
    $path = Join-Path $protocol $relative
    $goOption = Select-String -LiteralPath $path -Pattern '^\s*option\s+go_package\s*=\s*"([^"]+)"\s*;'
    $goPackage = if ($goOption) { $goOption.Matches.Groups[1].Value }
    if ($source.schema.goPackageMappings -and $source.schema.goPackageMappings.Contains($name)) {
        $goPackage = $source.schema.goPackageMappings[$name]
    }
    if (!$goPackage) { throw "协议缺少 Go 包声明：$name" }
    $importPath = ($goPackage -split ';')[0]
    if (!$importPath.StartsWith("$moduleName/", [StringComparison]::Ordinal)) {
        throw "协议 $name 的 Go 包必须属于模块 $moduleName。可通过 schema.goPackageMappings 指定映射。"
    }
    $packageDirectory = $importPath.Substring($moduleName.Length + 1)
    if ($packageDirectory -cnotmatch '^[A-Za-z0-9_-]+(?:/[A-Za-z0-9_-]+)*$') {
        throw "Go 包目录格式无效：$packageDirectory"
    }
    $isMainPackage = $importPath -ceq $source.schema.goPackage
    $goDirectory = if ($GoOutputDirectory -and $isMainPackage) {
        $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($GoOutputDirectory)
    } else { Join-Path $ServerRoot $packageDirectory }
    $shared = $product -and $name -ceq 'framework_protocol.proto'
    if ($shared -and (Get-FileHash -LiteralPath $path).Hash -ne
        (Get-FileHash -LiteralPath (Join-Path $referenceRoot 'protocol/schema/framework_protocol.proto')).Hash) {
        throw '产品复用的框架会话协议与公共 AOT 源文件不一致。'
    }
    $csharpStem = [regex]::Replace($stem, '(^|_|(?<=[0-9]))([a-z])', { param($m) $m.Groups[2].Value.ToUpperInvariant() }).Replace('_', '')
    [pscustomobject]@{
        Name = $name
        Path = $path
        Stem = $stem
        CSharp = "$csharpStem.cs"
        Shared = $shared
        GoDirectory = $goDirectory
        GoPackage = $goPackage
        Main = $isMainPackage
    }
}
$files = @($files)
$primary = @($files | Where-Object Main | Select-Object -First 1)
if (!$primary -or (@($files.Name | Sort-Object -Unique).Count -ne $files.Count)) {
    throw 'schema.files 必须列出唯一的协议文件且包含 schema.goPackage 对应的主协议。'
}
if ($product -and !($files | Where-Object Shared)) {
    throw '共用 AOT 会话类型的产品协议必须包含公共 framework_protocol.proto。'
}
if (!$GoManifestOutput) { $GoManifestOutput = Join-Path $ServerRoot 'internal/api/protocol_manifest_gen.go' }
$dependencies = Join-Path $protocol 'unity.dependencies.json'
if (!(Test-Path -LiteralPath $dependencies -PathType Leaf)) {
    $dependencies = Join-Path $referenceRoot 'protocol/unity.dependencies.json'
}
[pscustomobject]@{
    ReferenceRoot = $referenceRoot
    Protocol = $protocol
    SchemaRoot = $schemaRoot
    Files = $files
    Product = $product
    Descriptor = "$($primary[0].Stem).pb"
    Dependencies = $dependencies
    GoManifest = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($GoManifestOutput)
}

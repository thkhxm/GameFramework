[CmdletBinding()]
param(
    [string]$ProjectPath = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$resolvedProject = (Resolve-Path -LiteralPath $ProjectPath).Path
$ciScript = Join-Path $resolvedProject 'Tools\CI\Invoke-FrameworkCI.ps1'
$pathContractScript = Join-Path $resolvedProject 'Tools\CI\FrameworkPathContracts.ps1'
$developmentRollbackScript = Join-Path `
    $resolvedProject `
    'Tools\Build\Test-DevelopmentWindowsArchiveRollback.ps1'
if (-not (Test-Path -LiteralPath $ciScript -PathType Leaf)) {
    throw "发布归档契约缺少 CI 脚本：$ciScript。"
}
if (-not (Test-Path -LiteralPath $pathContractScript -PathType Leaf)) {
    throw "发布归档契约缺少跨平台路径实现：$pathContractScript。"
}
if (-not (Test-Path -LiteralPath $developmentRollbackScript -PathType Leaf)) {
    throw "Development Windows 归档契约缺少隔离回滚验证脚本：$developmentRollbackScript。"
}
. $pathContractScript

function Get-PowerShellCommandAsts {
    param(
        [Parameter(Mandatory = $true)]
        [System.Management.Automation.Language.Ast]$Ast,

        [Parameter(Mandatory = $true)]
        [string]$CommandName
    )

    return @($Ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst]
            }, $true) | Where-Object {
            $_.GetCommandName() -ceq $CommandName
        })
}

$tokens = $null
$parseErrors = $null
$ciAst = [System.Management.Automation.Language.Parser]::ParseFile(
    $ciScript,
    [ref]$tokens,
    [ref]$parseErrors)
if (@($parseErrors).Count -ne 0) {
    throw "CI 脚本语法解析失败：$(@($parseErrors | ForEach-Object Message) -join '；')"
}

$rollbackTokens = $null
$rollbackParseErrors = $null
$rollbackAst = [System.Management.Automation.Language.Parser]::ParseFile(
    $developmentRollbackScript,
    [ref]$rollbackTokens,
    [ref]$rollbackParseErrors)
if (@($rollbackParseErrors).Count -ne 0) {
    throw "Development Windows 归档回滚脚本语法解析失败：$(@($rollbackParseErrors | ForEach-Object Message) -join '；')"
}

$pathTokens = $null
$pathParseErrors = $null
$pathContractAst = [System.Management.Automation.Language.Parser]::ParseFile(
    $pathContractScript,
    [ref]$pathTokens,
    [ref]$pathParseErrors)
if (@($pathParseErrors).Count -ne 0) {
    throw "共享路径与 Git 状态合同语法解析失败：$(@($pathParseErrors | ForEach-Object Message) -join '；')"
}
$pathContractSource = Get-Content `
    -LiteralPath $pathContractScript `
    -Raw `
    -Encoding UTF8
foreach ($requiredToken in @(
        'Get-FrameworkFrozenGitStatusExcludedRelativePaths',
        'Assets/TextMesh Pro/Fonts/LiberationSans.ttf',
        'Get-FrameworkGitStatus',
        '[Diagnostics.ProcessStartInfo]::new()',
        '$processInfo.ArgumentList.Add',
        '$processInfo.Environment.Keys',
        "StartsWith('GIT_'",
        '$processInfo.Environment.Remove',
        "`$processInfo.Environment['GIT_OPTIONAL_LOCKS'] = '0'",
        ':(top,literal,exclude)',
        '--untracked-files=$UntrackedFiles')) {
    if (-not $pathContractSource.Contains($requiredToken)) {
        throw "共享 Git 状态实现缺少精确隔离合同：$requiredToken。"
    }
}
$pathContractDirectGitStatusCommands = @(Get-PowerShellCommandAsts `
        -Ast $pathContractAst `
        -CommandName 'git' | Where-Object {
        @($_.CommandElements | ForEach-Object { $_.Extent.Text }) -contains 'status'
    })
if ($pathContractDirectGitStatusCommands.Count -ne 0) {
    throw '共享 Git 状态实现不得退化为 PowerShell 直接 Git status 调用。'
}

$rollbackSource = Get-Content `
    -LiteralPath $developmentRollbackScript `
    -Raw `
    -Encoding UTF8
foreach ($requiredToken in @(
        'archive-manifest.json',
        "'development-windows'",
        "'Windows'",
        'Player\TGFFramework.exe',
        'Invoke-WindowsPlayerSmoke.ps1',
        '[IO.Compression.ZipFile]::OpenRead',
        'Get-SafeRelativePath',
        'sourceRevision',
        'packageVersion',
        'buildNumber',
        "'buildProfile'",
        'builtinCatalogCount',
        'Get-FrameworkFrozenGitStatusExcludedRelativePaths',
        'Get-FrameworkGitStatus',
        '-UntrackedFiles no',
        '-ExcludedRelativePaths $frozenGitStatusExcludedRelativePaths',
        '[FRAMEWORK_WINDOWS_PLAYER_SMOKE_READY]',
        '[FRAMEWORK_DEVELOPMENT_ARCHIVE_ROLLBACK_READY]')) {
    if (-not $rollbackSource.Contains($requiredToken)) {
        throw "Development Windows 归档回滚脚本缺少严格合同：$requiredToken。"
    }
}
if ($rollbackSource.Contains('status --porcelain')) {
    throw 'Development Windows 归档回滚仍残留通用直接 Git status 字符串。'
}
$rollbackDirectGitStatusCommands = @(Get-PowerShellCommandAsts `
        -Ast $rollbackAst `
        -CommandName 'git' | Where-Object {
        @($_.CommandElements | ForEach-Object { $_.Extent.Text }) -contains 'status'
    })
if ($rollbackDirectGitStatusCommands.Count -ne 0 -or
    @(Get-PowerShellCommandAsts -Ast $rollbackAst -CommandName 'Get-FrameworkGitStatus').Count -ne 1 -or
    @(Get-PowerShellCommandAsts `
            -Ast $rollbackAst `
            -CommandName 'Get-FrameworkFrozenGitStatusExcludedRelativePaths').Count -ne 1) {
    throw 'Development Windows 归档回滚没有唯一复用共享冻结路径与 Git 状态函数。'
}
if ($rollbackSource.Contains('ExtractToDirectory')) {
    throw 'Development Windows 归档回滚不得使用无法逐条执行路径边界检查的 ExtractToDirectory。'
}
$rollbackManifestIndex = $rollbackSource.IndexOf(
    'archive-manifest.json',
    [StringComparison]::Ordinal)
$rollbackSmokeIndex = $rollbackSource.LastIndexOf(
    '[FRAMEWORK_WINDOWS_PLAYER_SMOKE_READY]',
    [StringComparison]::Ordinal)
$rollbackReadyIndex = $rollbackSource.LastIndexOf(
    '[FRAMEWORK_DEVELOPMENT_ARCHIVE_ROLLBACK_READY]',
    [StringComparison]::Ordinal)
if ($rollbackManifestIndex -lt 0 -or
    $rollbackSmokeIndex -le $rollbackManifestIndex -or
    $rollbackReadyIndex -le $rollbackSmokeIndex) {
    throw 'Development Windows 归档回滚必须先验证清单闭包，再验证解包 Player 冒烟，最后输出严格成功标记。'
}

$source = Get-Content -LiteralPath $ciScript -Raw -Encoding UTF8
foreach ($requiredToken in @(
        'Get-FrameworkFrozenGitStatusExcludedRelativePaths',
        'Get-FrameworkGitStatus',
        '-UntrackedFiles normal',
        '-UntrackedFiles all',
        '-ExcludedRelativePaths $script:frozenGitStatusExcludedRelativePaths',
        "'BuildinCatalog.json'",
        "'BuildinCatalog.bytes'",
        '$builtinCatalogRelativePaths',
        'builtinCatalogCount = $builtinCatalogRelativePaths.Count',
        '$archivedPaths -cnotcontains $catalogRelativePath',
        'Get-SafeRelativePath',
        '$packageVersionRoot = if ($null -ne $preparedContentRoot)',
        '$builtinRoot = if ($null -ne $preparedContentRoot)',
        'Resources\SBP\$sbpTarget\$packageName\$PackageVersion',
        'Resources\Builtin\$packageName',
        'schemaVersion = 2')) {
    if (-not $source.Contains($requiredToken)) {
        throw "发布归档缺少六包 Builtin Catalog 闭包契约：$requiredToken。"
    }
}
if ($source.Contains('status --porcelain')) {
    throw 'CI 仍残留通用直接 Git status 字符串。'
}
$ciDirectGitStatusCommands = @(Get-PowerShellCommandAsts `
        -Ast $ciAst `
        -CommandName 'git' | Where-Object {
        @($_.CommandElements | ForEach-Object { $_.Extent.Text }) -contains 'status'
    })
if ($ciDirectGitStatusCommands.Count -ne 0 -or
    @(Get-PowerShellCommandAsts -Ast $ciAst -CommandName 'Get-FrameworkGitStatus').Count -ne 3 -or
    @(Get-PowerShellCommandAsts `
            -Ast $ciAst `
            -CommandName 'Get-FrameworkFrozenGitStatusExcludedRelativePaths').Count -ne 1) {
    throw 'CI 初始、中段、事务审计与最终门没有统一复用共享冻结路径与 Git 状态函数。'
}
if ($source -match '\.FullName\.Substring\(') {
    throw 'CI 仍在用平台相关 Substring/TrimStart 推导文件相对路径。'
}

if ($source -notmatch '(?s)foreach \(\$manifestName in @\(.{0,300}BuildinCatalog\.json.{0,200}BuildinCatalog\.bytes.{0,500}Copy-RequiredFile') {
    throw '发布归档没有把两份 BuildinCatalog 作为每包必需文件复制。'
}
if ($source -notmatch '(?s)\$versionText\s*=\s*\[IO\.File\]::ReadAllText\(.{0,300}\$versionText -cne \$PackageVersion') {
    throw '发布归档必须按 YooAsset 运行时语义精确比较 Builtin 版本原文。'
}
if ($source -notmatch '(?s)function Save-PreparedReleaseAndroidContent.{0,7000}Resources\\SBP.{0,2000}Resources\\Builtin.{0,3000}prepared-content\.json') {
    throw 'Android 第一段准备内容没有固化六包 SBP/Builtin 全闭包与逐文件摘要。'
}
if ($source -notmatch '(?s)\$packageVersionRoot = if \(\$null -ne \$preparedContentRoot\).{0,500}Resources\\SBP.{0,800}\$builtinRoot = if \(\$null -ne \$preparedContentRoot\).{0,400}Resources\\Builtin') {
    throw 'Android 第二段最终归档没有只从已复核的准备内容快照读取 SBP/Builtin。'
}

$catalogAssertionIndex = $source.IndexOf(
    '$archivedPaths -cnotcontains $catalogRelativePath',
    [StringComparison]::Ordinal)
$manifestIndex = $source.IndexOf('$archiveManifest = [ordered]@{', [StringComparison]::Ordinal)
$compressIndex = $source.IndexOf('Compress-Archive', [StringComparison]::Ordinal)
if ($catalogAssertionIndex -lt 0 -or
    $manifestIndex -le $catalogAssertionIndex -or
    $compressIndex -le $manifestIndex) {
    throw '发布归档必须在写 archive-manifest 和压缩前断言六包共十二份 Catalog 已进入暂存闭包。'
}

$temporaryBase = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$temporaryRoot = Join-Path `
    $temporaryBase `
    ('TGF-Path-Contract-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path (Join-Path $temporaryRoot 'nested') -Force | Out-Null
try {
    $nestedFile = Join-Path (Join-Path $temporaryRoot 'nested') 'file.txt'
    Set-Content -LiteralPath $nestedFile -Value '路径契约' -Encoding utf8NoBOM
    $relative = Get-SafeRelativePath `
        -RootPath $temporaryRoot `
        -FullPath $nestedFile `
        -Description '路径契约正例'
    if ($relative -cne 'nested/file.txt') {
        throw "跨平台相对路径没有规范为正斜杠：$relative。"
    }

    $outside = Join-Path `
        ([IO.Path]::GetDirectoryName($temporaryRoot)) `
        ('outside-' + [Guid]::NewGuid().ToString('N'))
    foreach ($invalidPath in @($temporaryRoot, $outside)) {
        $rejected = $false
        try {
            Get-SafeRelativePath `
                -RootPath $temporaryRoot `
                -FullPath $invalidPath `
                -Description '路径契约负例' | Out-Null
        }
        catch {
            $rejected = $true
        }
        if (-not $rejected) {
            throw "跨平台相对路径错误接受根目录本身或越界目标：$invalidPath。"
        }
    }
}
finally {
    [void](Get-SafeRelativePath `
            -RootPath $temporaryBase `
            -FullPath $temporaryRoot `
            -Description '路径契约临时目录清理边界')
    Remove-Item -LiteralPath $temporaryRoot -Recurse -Force
}

$fixtureBuildNumber = 'rollback-path-' + [Guid]::NewGuid().ToString('N')
$fixtureArchiveDirectory = Join-Path `
    $resolvedProject `
    "Artifacts\Archives\$fixtureBuildNumber"
$fixtureArchivePath = Join-Path $fixtureArchiveDirectory 'development-windows.zip'
$fixtureValidationDirectory = Join-Path `
    $resolvedProject `
    "Artifacts\ArchiveValidation\$fixtureBuildNumber"
foreach ($fixturePath in @($fixtureArchiveDirectory, $fixtureValidationDirectory)) {
    if (Test-Path -LiteralPath $fixturePath) {
        throw "归档回滚路径负例目录已存在：$fixturePath。"
    }
}
New-Item -ItemType Directory -Path $fixtureArchiveDirectory -Force | Out-Null
try {
    $fixtureArchive = [IO.Compression.ZipFile]::Open(
        $fixtureArchivePath,
        [IO.Compression.ZipArchiveMode]::Create)
    try {
        $escapeEntry = $fixtureArchive.CreateEntry('../escape.txt')
        $escapeWriter = [IO.StreamWriter]::new(
            $escapeEntry.Open(),
            [Text.UTF8Encoding]::new($false))
        try {
            $escapeWriter.Write('路径越界负例')
        }
        finally {
            $escapeWriter.Dispose()
        }
    }
    finally {
        $fixtureArchive.Dispose()
    }

    $headRevision = (& git -C $resolvedProject rev-parse HEAD).Trim().ToLowerInvariant()
    $negativeOutput = @(& pwsh -NoProfile `
            -File $developmentRollbackScript `
            -ProjectPath $resolvedProject `
            -ArchivePath $fixtureArchivePath `
            -BuildNumber $fixtureBuildNumber `
            -PackageVersion 'rollback-path-fixture' `
            -SourceRevision $headRevision 2>&1 |
        ForEach-Object { $_.ToString() })
    $negativeExitCode = $LASTEXITCODE
    if ($negativeExitCode -eq 0 -or
        ($negativeOutput -join [Environment]::NewLine) -notmatch
            'ZIP 条目路径\s+包含空段、当前目录或父目录') {
        throw (
            'Development Windows 归档回滚没有按预期拒绝 ZIP 父目录越界条目；' +
            "退出码 $negativeExitCode；输出：" +
            ($negativeOutput -join [Environment]::NewLine))
    }
}
finally {
    foreach ($fixturePath in @($fixtureArchiveDirectory, $fixtureValidationDirectory)) {
        if (Test-Path -LiteralPath $fixturePath) {
            [void](Get-SafeRelativePath `
                    -RootPath $resolvedProject `
                    -FullPath $fixturePath `
                    -Description '归档回滚路径负例清理边界')
            Remove-Item -LiteralPath $fixturePath -Recurse -Force
        }
    }
}

Write-Output '[FRAMEWORK_RELEASE_ARCHIVE_CONTRACT_READY] 六包 SBP/Builtin Catalog 与归档清单闭包契约通过。'

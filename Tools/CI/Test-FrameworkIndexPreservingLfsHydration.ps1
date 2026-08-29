[CmdletBinding()]
param(
    [string]$ProjectRoot
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-FrameworkHydrationTest {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [bool]$Condition,

        [Parameter(Mandatory = $true)]
        [string]$Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

function Assert-FrameworkHydrationTestThrows {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [scriptblock]$Action,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $threw = $false
    try {
        $null = & $Action
    }
    catch {
        $threw = $true
    }
    Assert-FrameworkHydrationTest `
        -Condition $threw `
        -Message "$Description 应当失败。"
}

if ([string]::IsNullOrWhiteSpace($ProjectRoot)) {
    $ProjectRoot = [IO.Path]::GetFullPath(
        [IO.Path]::Combine($PSScriptRoot, '..', '..'))
}
else {
    $ProjectRoot = [IO.Path]::GetFullPath($ProjectRoot)
}

$implementationPath = [IO.Path]::Combine(
    $PSScriptRoot,
    'FrameworkIndexPreservingLfsHydration.ps1')
$entryPath = [IO.Path]::Combine(
    $PSScriptRoot,
    'Invoke-FrameworkIndexPreservingLfsHydration.ps1')
$testPath = [IO.Path]::Combine(
    $PSScriptRoot,
    'Test-FrameworkIndexPreservingLfsHydration.ps1')
$scriptPaths = @($implementationPath, $entryPath, $testPath)
$asts = @{}
$sources = @{}
foreach ($scriptPath in $scriptPaths) {
    if (-not [IO.File]::Exists($scriptPath)) {
        throw "测试目标脚本不存在：$scriptPath。"
    }
    $tokens = $null
    $parseErrors = $null
    $ast = [Management.Automation.Language.Parser]::ParseFile(
        $scriptPath,
        [ref]$tokens,
        [ref]$parseErrors)
    if ($parseErrors.Count -ne 0) {
        throw "脚本 AST 解析失败：$scriptPath；$($parseErrors.Message -join ' | ')"
    }
    $asts[$scriptPath] = $ast
    $sources[$scriptPath] = [IO.File]::ReadAllText($scriptPath)
}

$entryAst = $asts[$entryPath]
$implementationAst = $asts[$implementationPath]
$requiredParameters = @(
    'ProjectRoot',
    'GitPath',
    'GitLfsPath',
    'SharedLfsStorage',
    'ExpectedHead',
    'FrozenRelativePath',
    'ExpectedPointerPathCount',
    'ExpectedUniqueOidCount',
    'ExpectedEntityByteCount',
    'PreflightOnly')
$actualParameters = @($entryAst.ParamBlock.Parameters | ForEach-Object {
        $_.Name.VariablePath.UserPath
    })
foreach ($requiredParameter in $requiredParameters) {
    Assert-FrameworkHydrationTest `
        -Condition ($actualParameters -ccontains $requiredParameter) `
        -Message "正式入口缺少参数：$requiredParameter。"
}

$helperCommands = @($implementationAst.FindAll({
            param($node)
            $node -is [Management.Automation.Language.CommandAst] -and
            $node.GetCommandName() -ceq 'Get-FrameworkGitStatus'
        }, $true))
Assert-FrameworkHydrationTest `
    -Condition ($helperCommands.Count -eq 1) `
    -Message '共享 helper 调用数量必须精确为 1。'
$helperSplatVariables = @($helperCommands[0].CommandElements | Where-Object {
        $_ -is [Management.Automation.Language.VariableExpressionAst] -and
        $_.Splatted -and
        $_.VariablePath.UserPath -ceq 'helperArguments'
    })
Assert-FrameworkHydrationTest `
    -Condition ($helperSplatVariables.Count -eq 1) `
    -Message '共享 helper 必须使用命名 hashtable splatting。'

$forbiddenFragments = @(
    ('git-lfs ' + 'checkout'),
    ('git lfs ' + 'checkout'),
    ('git ' + 'checkout'),
    ('git ' + 'restore'),
    ('update' + '-index'),
    ('git ' + 'add'),
    ('GIT_' + 'INDEX_FILE'),
    ('alternate' + ' index'),
    ('filter.' + 'lfs'),
    ('git-lfs ' + 'install'),
    ('git lfs ' + 'install'),
    ('[IO.File]' + '::Copy'),
    ('[System.IO.File]' + '::Copy'),
    ('Get-' + 'Command'),
    ('where' + '.exe'))
foreach ($scriptPath in $scriptPaths) {
    $source = [string]$sources[$scriptPath]
    foreach ($forbiddenFragment in $forbiddenFragments) {
        Assert-FrameworkHydrationTest `
            -Condition ($source.IndexOf(
                    $forbiddenFragment,
                    [StringComparison]::OrdinalIgnoreCase) -lt 0) `
            -Message "脚本包含禁止片段：$forbiddenFragment；$scriptPath。"
    }
}

$suffixName = 'Suf' + 'fix'
$productionAsts = @($implementationAst, $entryAst)
foreach ($productionAst in $productionAsts) {
    $suffixParameters = @($productionAst.FindAll({
                param($node)
                $node -is [Management.Automation.Language.ParameterAst] -and
                $node.Name.VariablePath.UserPath -ceq $suffixName
            }, $true))
    $suffixArguments = @($productionAst.FindAll({
                param($node)
                $node -is [Management.Automation.Language.CommandParameterAst] -and
                $node.ParameterName -ceq $suffixName
            }, $true))
    Assert-FrameworkHydrationTest `
        -Condition ($suffixParameters.Count -eq 0 -and
            $suffixArguments.Count -eq 0) `
        -Message '生产脚本不得设计或调用空后缀参数。'
}

$manifestFunctions = @($implementationAst.FindAll({
            param($node)
            $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
            $node.Name -ceq 'Get-FrameworkHydrationPointerManifest'
        }, $true))
Assert-FrameworkHydrationTest `
    -Condition ($manifestFunctions.Count -eq 1) `
    -Message 'pointer 清单函数必须唯一。'
$manifestText = $manifestFunctions[0].Extent.Text
$frozenSkipIndex = $manifestText.IndexOf(
    '$treeRecord.Path -ceq $FrozenRelativePath',
    [StringComparison]::Ordinal)
$catFileIndex = $manifestText.IndexOf(
    "'cat-file'",
    [StringComparison]::Ordinal)
Assert-FrameworkHydrationTest `
    -Condition ($frozenSkipIndex -ge 0 -and
        $catFileIndex -gt $frozenSkipIndex -and
        $manifestText.IndexOf(
            'continue',
            $frozenSkipIndex,
            $catFileIndex - $frozenSkipIndex,
            [StringComparison]::Ordinal) -ge 0) `
    -Message '冻结字体必须在 cat-file 前精确跳过。'

$implementationSource = [string]$sources[$implementationPath]
$forwardFunctionIndex = $implementationSource.IndexOf(
    'function Invoke-FrameworkHydrationForwardReplacement',
    [StringComparison]::Ordinal)
$rollbackFunctionIndex = $implementationSource.IndexOf(
    'function Invoke-FrameworkHydrationRollbackReplacement',
    [StringComparison]::Ordinal)
$reverseLoop = 'for ($index = $replacements.Count - 1; $index -ge 0; $index--)'
Assert-FrameworkHydrationTest `
    -Condition ($forwardFunctionIndex -ge 0 -and
        $rollbackFunctionIndex -gt $forwardFunctionIndex -and
        $implementationSource.IndexOf(
            'IsNullOrWhiteSpace($BackupPath)',
            $forwardFunctionIndex,
            $rollbackFunctionIndex - $forwardFunctionIndex,
            [StringComparison]::Ordinal) -ge 0 -and
        $implementationSource.IndexOf(
            '[IO.File]::Replace(',
            $forwardFunctionIndex,
            $rollbackFunctionIndex - $forwardFunctionIndex,
            [StringComparison]::Ordinal) -ge 0) `
    -Message '前向替换必须使用非空 backup 的 File.Replace。'
$cleanupFunctionIndex = $implementationSource.IndexOf(
    'function Remove-FrameworkHydrationTransactionFiles',
    [StringComparison]::Ordinal)
Assert-FrameworkHydrationTest `
    -Condition ($cleanupFunctionIndex -gt $rollbackFunctionIndex -and
        $implementationSource.IndexOf(
            'IsNullOrWhiteSpace($DiscardPath)',
            $rollbackFunctionIndex,
            $cleanupFunctionIndex - $rollbackFunctionIndex,
            [StringComparison]::Ordinal) -ge 0 -and
        $implementationSource.IndexOf(
            '[IO.File]::Replace(',
            $rollbackFunctionIndex,
            $cleanupFunctionIndex - $rollbackFunctionIndex,
            [StringComparison]::Ordinal) -ge 0 -and
        $implementationSource.IndexOf(
            $reverseLoop,
            [StringComparison]::Ordinal) -ge 0) `
    -Message '回滚必须使用非空 discard 并按逆序执行。'

$entrySource = [string]$sources[$entryPath]
$preflightMarker = '[FRAMEWORK_INDEX_PRESERVING_LFS_PREFLIGHT_READY]'
$hydrationMarker = '[FRAMEWORK_INDEX_PRESERVING_LFS_HYDRATION_READY]'
Assert-FrameworkHydrationTest `
    -Condition (([regex]::Matches(
                $entrySource,
                [regex]::Escape($preflightMarker))).Count -eq 1) `
    -Message 'Preflight marker 必须唯一。'
Assert-FrameworkHydrationTest `
    -Condition (([regex]::Matches(
                $entrySource,
                [regex]::Escape($hydrationMarker))).Count -eq 1) `
    -Message 'Hydration marker 必须唯一。'

$scriptHashesBefore = @{}
foreach ($scriptPath in $scriptPaths) {
    $scriptHashesBefore[$scriptPath] = (
        Get-FileHash -LiteralPath $scriptPath -Algorithm SHA256
    ).Hash.ToLowerInvariant()
}

. $implementationPath

$canonicalTempRoot = Get-FrameworkHydrationCanonicalTempRoot
$tailSeparator = [IO.Path]::DirectorySeparatorChar
$canonicalVariants = @(
    (Get-FrameworkHydrationCanonicalTempRoot `
        -TempPath $canonicalTempRoot)
    (Get-FrameworkHydrationCanonicalTempRoot `
        -TempPath ($canonicalTempRoot + $tailSeparator))
    (Get-FrameworkHydrationCanonicalTempRoot `
        -TempPath ($canonicalTempRoot + $tailSeparator + $tailSeparator))
)
Assert-FrameworkHydrationTest `
    -Condition ($canonicalVariants.Count -eq 3 -and
        $canonicalVariants[0] -ceq $canonicalVariants[1] -and
        $canonicalVariants[1] -ceq $canonicalVariants[2]) `
    -Message '系统 Temp 的 0/1/2 个尾分隔符必须规范化为同一路径。'

$taskRoot = $null
try {
    $taskRoot = New-FrameworkHydrationTaskRoot
    Assert-FrameworkHydrationTaskRootBoundary `
        -TaskRoot $taskRoot `
        -CanonicalTempRoot $canonicalTempRoot
    Assert-FrameworkHydrationTreeWithoutReparse -Root $taskRoot
    $validContainedPath = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'valid/path.bin'
    Assert-FrameworkHydrationTest `
        -Condition ($validContainedPath.StartsWith(
                $taskRoot + [IO.Path]::DirectorySeparatorChar,
                [StringComparison]::OrdinalIgnoreCase)) `
        -Message '合法相对路径必须解析到根内。'
    Assert-FrameworkHydrationTestThrows `
        -Description '空相对路径' `
        -Action {
            Resolve-FrameworkHydrationContainedPath `
                -Root $taskRoot `
                -RelativePath ''
        }
    Assert-FrameworkHydrationTestThrows `
        -Description '点相对路径' `
        -Action {
            Resolve-FrameworkHydrationContainedPath `
                -Root $taskRoot `
                -RelativePath '.'
        }
    Assert-FrameworkHydrationTestThrows `
        -Description '父目录穿越路径' `
        -Action {
            Resolve-FrameworkHydrationContainedPath `
                -Root $taskRoot `
                -RelativePath '../outside.bin'
        }
    Assert-FrameworkHydrationTestThrows `
        -Description '中间穿越路径' `
        -Action {
            Resolve-FrameworkHydrationContainedPath `
                -Root $taskRoot `
                -RelativePath 'a/../outside.bin'
        }
    $rootedNegativePath = [IO.Path]::Combine(
        [IO.Path]::GetPathRoot($taskRoot),
        'framework-hydration-rooted-negative.bin')
    Assert-FrameworkHydrationTestThrows `
        -Description 'rooted 相对路径' `
        -Action {
            Resolve-FrameworkHydrationContainedPath `
                -Root $taskRoot `
                -RelativePath $rootedNegativePath
        }

    $echoScriptPath = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'transport/echo-bytes.ps1'
    $null = New-FrameworkHydrationContainedParentDirectory `
        -Root $taskRoot `
        -RelativePath 'transport/echo-bytes.ps1'
    $echoScript = @'
$inputStream = [Console]::OpenStandardInput()
$outputStream = [Console]::OpenStandardOutput()
$inputStream.CopyTo($outputStream)
$outputStream.Flush()
'@
    [IO.File]::WriteAllText(
        $echoScriptPath,
        $echoScript,
        [Text.UTF8Encoding]::new($false))
    [byte[]]$transportBytes = @(
        0, 255, 1, 2, 3, 4, 5, 6, 7, 8,
        9, 10, 13, 27, 31, 32, 64, 65, 90, 97,
        122, 127, 128, 129, 200, 201, 250, 251, 252)
    Assert-FrameworkHydrationTest `
        -Condition ($transportBytes.Length -eq 29) `
        -Message 'transport 夹具必须精确为 29 字节。'
    $pwshPath = [IO.Path]::Combine($PSHOME, 'pwsh.exe')
    $memoryResults = @(Invoke-FrameworkHydrationProcessBytes `
            -FilePath $pwshPath `
            -ArgumentList @('-NoProfile', '-File', $echoScriptPath) `
            -WorkingDirectory $taskRoot `
            -InputBytes $transportBytes)
    Assert-FrameworkHydrationTest `
        -Condition ($memoryResults.Count -eq 1 -and
            $memoryResults[0] -is [pscustomobject] -and
            $memoryResults[0].ExitCode -eq 0 -and
            (Test-FrameworkHydrationBytesEqual `
                -Left ([byte[]]$memoryResults[0].Stdout) `
                -Right $transportBytes)) `
        -Message 'memory transport 必须返回单一对象与逐字节一致的 stdout。'
    $toFilePath = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'transport/to-file.bin'
    $toFileResults = @(Invoke-FrameworkHydrationProcessToFile `
            -FilePath $pwshPath `
            -ArgumentList @('-NoProfile', '-File', $echoScriptPath) `
            -WorkingDirectory $taskRoot `
            -InputBytes $transportBytes `
            -OutputPath $toFilePath)
    Assert-FrameworkHydrationTest `
        -Condition ($toFileResults.Count -eq 0 -and
            (Test-FrameworkHydrationBytesEqual `
                -Left ([IO.File]::ReadAllBytes($toFilePath)) `
                -Right $transportBytes)) `
        -Message 'to-file transport 成功流必须为 0 且逐字节一致。'
    $voidTaskResults = @($memoryResults + $toFileResults | Where-Object {
            $_.GetType().FullName -ceq
                'System.Threading.Tasks.VoidTaskResult'
        })
    Assert-FrameworkHydrationTest `
        -Condition ($voidTaskResults.Count -eq 0) `
        -Message 'transport 成功流不得包含 VoidTaskResult。'

    foreach ($scriptPath in $scriptPaths) {
        $afterHash = (Get-FileHash `
                -LiteralPath $scriptPath `
                -Algorithm SHA256).Hash.ToLowerInvariant()
        Assert-FrameworkHydrationTest `
            -Condition ($afterHash -ceq $scriptHashesBefore[$scriptPath]) `
            -Message "transport 测试前后脚本摘要必须不变：$scriptPath。"
    }

    $singleStageRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'replace-single/stage'
    $singleDestinationRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'replace-single/destination'
    $singleBackupRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'replace-single/backup'
    foreach ($root in @(
            $singleStageRoot,
            $singleDestinationRoot,
            $singleBackupRoot)) {
        $null = [IO.Directory]::CreateDirectory($root)
    }
    $singleRelativePath = 'nested/file.bin'
    $singleStagePath = New-FrameworkHydrationContainedParentDirectory `
        -Root $singleStageRoot `
        -RelativePath $singleRelativePath
    $singleDestinationPath =
        New-FrameworkHydrationContainedParentDirectory `
            -Root $singleDestinationRoot `
            -RelativePath $singleRelativePath
    $singleBackupPath = New-FrameworkHydrationContainedParentDirectory `
        -Root $singleBackupRoot `
        -RelativePath $singleRelativePath
    [byte[]]$singleOldBytes = @(10, 11, 12, 13)
    [byte[]]$singleNewBytes = @(20, 21, 22, 23, 24)
    [IO.File]::WriteAllBytes($singleStagePath, $singleNewBytes)
    [IO.File]::WriteAllBytes($singleDestinationPath, $singleOldBytes)
    Assert-FrameworkHydrationSameVolume -Paths @(
        $singleStagePath,
        $singleDestinationPath,
        $singleBackupPath)
    $singleReplacement = Invoke-FrameworkHydrationForwardReplacement `
        -SourcePath $singleStagePath `
        -DestinationPath $singleDestinationPath `
        -BackupPath $singleBackupPath `
        -RelativePath $singleRelativePath
    Assert-FrameworkHydrationTest `
        -Condition (-not [IO.File]::Exists($singleStagePath) -and
            (Test-FrameworkHydrationBytesEqual `
                -Left ([IO.File]::ReadAllBytes($singleDestinationPath)) `
                -Right $singleNewBytes) -and
            (Test-FrameworkHydrationBytesEqual `
                -Left ([IO.File]::ReadAllBytes($singleBackupPath)) `
                -Right $singleOldBytes)) `
        -Message '单文件前向 File.Replace 字节语义不符。'
    Remove-FrameworkHydrationTransactionFiles `
        -Replacements @($singleReplacement)
    Assert-FrameworkHydrationTest `
        -Condition (-not [IO.File]::Exists($singleBackupPath)) `
        -Message '单文件成功路径必须清理 backup。'

    $transactionStageRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'replace-rollback/stage'
    $transactionDestinationRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'replace-rollback/destination'
    $transactionBackupRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'replace-rollback/backup'
    $transactionDiscardRoot = Resolve-FrameworkHydrationContainedPath `
        -Root $taskRoot `
        -RelativePath 'replace-rollback/discard'
    foreach ($root in @(
            $transactionStageRoot,
            $transactionDestinationRoot,
            $transactionBackupRoot,
            $transactionDiscardRoot)) {
        $null = [IO.Directory]::CreateDirectory($root)
    }
    $transactionRecords = @(
        [pscustomobject]@{
            RelativePath = 'one.bin'
            OldBytes = [byte[]]@(1, 1, 1)
            NewBytes = [byte[]]@(2, 2, 2, 2)
        },
        [pscustomobject]@{
            RelativePath = 'two.bin'
            OldBytes = [byte[]]@(3, 3, 3)
            NewBytes = [byte[]]@(4, 4, 4, 4)
        })
    foreach ($record in $transactionRecords) {
        $stagePath = New-FrameworkHydrationContainedParentDirectory `
            -Root $transactionStageRoot `
            -RelativePath $record.RelativePath
        $destinationPath = New-FrameworkHydrationContainedParentDirectory `
            -Root $transactionDestinationRoot `
            -RelativePath $record.RelativePath
        [IO.File]::WriteAllBytes($stagePath, $record.NewBytes)
        [IO.File]::WriteAllBytes($destinationPath, $record.OldBytes)
    }
    $completedReplacements = [Collections.Generic.List[object]]::new()
    $injected = $false
    try {
        for ($recordIndex = 0;
            $recordIndex -lt $transactionRecords.Count;
            $recordIndex++) {
            if ($recordIndex -eq 1) {
                $injected = $true
                throw '测试注入：第一项成功后停止。'
            }
            $record = $transactionRecords[$recordIndex]
            $stagePath = Resolve-FrameworkHydrationContainedPath `
                -Root $transactionStageRoot `
                -RelativePath $record.RelativePath
            $destinationPath = Resolve-FrameworkHydrationContainedPath `
                -Root $transactionDestinationRoot `
                -RelativePath $record.RelativePath
            $backupPath = New-FrameworkHydrationContainedParentDirectory `
                -Root $transactionBackupRoot `
                -RelativePath $record.RelativePath
            $replacement = Invoke-FrameworkHydrationForwardReplacement `
                -SourcePath $stagePath `
                -DestinationPath $destinationPath `
                -BackupPath $backupPath `
                -RelativePath $record.RelativePath
            $completedReplacements.Add($replacement)
        }
    }
    catch {
        Assert-FrameworkHydrationTest `
            -Condition $injected `
            -Message '两文件事务必须在第一项成功后由测试注入失败。'
    }
    Assert-FrameworkHydrationTest `
        -Condition ($completedReplacements.Count -eq 1) `
        -Message '注入失败前必须精确完成一次前向替换。'
    for ($rollbackIndex = $completedReplacements.Count - 1;
        $rollbackIndex -ge 0;
        $rollbackIndex--) {
        $replacement = $completedReplacements[$rollbackIndex]
        $discardPath = New-FrameworkHydrationContainedParentDirectory `
            -Root $transactionDiscardRoot `
            -RelativePath ([string]$replacement.RelativePath)
        Invoke-FrameworkHydrationRollbackReplacement `
            -Replacement $replacement `
            -DiscardPath $discardPath
    }
    foreach ($record in $transactionRecords) {
        $destinationPath = Resolve-FrameworkHydrationContainedPath `
            -Root $transactionDestinationRoot `
            -RelativePath $record.RelativePath
        Assert-FrameworkHydrationTest `
            -Condition (Test-FrameworkHydrationBytesEqual `
                -Left ([IO.File]::ReadAllBytes($destinationPath)) `
                -Right ([byte[]]$record.OldBytes)) `
            -Message "逆序回滚后 destination 未恢复旧字节：$($record.RelativePath)。"
    }
    $rolledBack = $completedReplacements[0]
    $discardMatchesNewBytes = Test-FrameworkHydrationBytesEqual `
        -Left ([IO.File]::ReadAllBytes([string]$rolledBack.DiscardPath)) `
        -Right ([byte[]]$transactionRecords[0].NewBytes)
    Assert-FrameworkHydrationTest `
        -Condition (-not [IO.File]::Exists([string]$rolledBack.BackupPath) -and
            [IO.File]::Exists([string]$rolledBack.DiscardPath) -and
            $discardMatchesNewBytes) `
        -Message '回滚必须消费 backup 并把新字节保存到 discard。'
    Remove-FrameworkHydrationTransactionFiles `
        -Replacements @($completedReplacements.ToArray())
    Assert-FrameworkHydrationTest `
        -Condition (-not [IO.File]::Exists([string]$rolledBack.DiscardPath)) `
        -Message '完整回滚验证后必须清理 discard。'

    Assert-FrameworkHydrationTreeWithoutReparse -Root $taskRoot

    $treeBuilder = [Text.StringBuilder]::new()
    $treeSizes = @(1L, 12L, 123L)
    foreach ($size in $treeSizes) {
        $null = $treeBuilder.Append(
            '100644 blob ' + ('a' * 40) +
            (' {0,7}' -f $size) + [char]9 +
            "size-$size.bin" + [char]0)
    }
    $treeBytes = [Text.UTF8Encoding]::new($false).GetBytes(
        $treeBuilder.ToString())
    $parsedTree = @(ConvertFrom-FrameworkHydrationLsTreeBytes `
            -Bytes $treeBytes)
    Assert-FrameworkHydrationTest `
        -Condition ($parsedTree.Count -eq 3 -and
            [long]$parsedTree[0].Size -eq 1 -and
            [long]$parsedTree[1].Size -eq 12 -and
            [long]$parsedTree[2].Size -eq 123) `
        -Message 'ls-tree size 左填充 1/12/123 解析失败。'

    $validPointerText =
        'version https://git-lfs.github.com/spec/v1' + [char]10 +
        'oid sha256:' + ('b' * 64) + [char]10 +
        'size 123' + [char]10
    $validPointerBytes = [Text.UTF8Encoding]::new($false).GetBytes(
        $validPointerText)
    $pointer = Get-FrameworkHydrationLfsPointerMetadata `
        -Bytes $validPointerBytes
    Assert-FrameworkHydrationTest `
        -Condition ($null -ne $pointer -and
            $pointer.Oid -ceq ('b' * 64) -and
            [long]$pointer.Size -eq 123) `
        -Message '严格三行 pointer 解析失败。'
    $invalidPointerTexts = @(
        ($validPointerText.Replace("`n", "`r`n"))
        ($validPointerText + 'extra' + [char]10)
        ($validPointerText.Replace(('b' * 64), ('B' * 64)))
        ($validPointerText.TrimEnd([char]10))
    )
    foreach ($invalidPointerText in $invalidPointerTexts) {
        $invalidPointer = Get-FrameworkHydrationLfsPointerMetadata `
            -Bytes ([Text.UTF8Encoding]::new($false).GetBytes(
                $invalidPointerText))
        Assert-FrameworkHydrationTest `
            -Condition ($null -eq $invalidPointer) `
            -Message '非严格 pointer 必须被拒绝。'
    }
}
finally {
    if (-not [string]::IsNullOrWhiteSpace($taskRoot) -and
        [IO.Directory]::Exists($taskRoot)) {
        Remove-FrameworkHydrationTaskRoot -TaskRoot $taskRoot
    }
}

Write-Output (
    '[FRAMEWORK_INDEX_PRESERVING_LFS_TEST_READY] ' +
    'astFiles=3;formalParameters=10;helperNamedSplat=1;' +
    'forbiddenFragments=0;frozenSkipBeforeCatFile=1;' +
    'suffixParameters=0;transportBytes=29;memoryObjects=1;' +
    'toFileOutput=0;voidTaskResults=0;tempTailVariants=3;' +
    'pathNegativeCases=5;forwardReplacements=2;rollbacks=1;' +
    'reparsePoints=0;lsTreeSyntheticRecords=3;strictPointer=1')

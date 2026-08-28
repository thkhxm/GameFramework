function Get-SafeRelativePath {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$FullPath,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $root = [IO.Path]::GetFullPath($RootPath)
    $full = [IO.Path]::GetFullPath($FullPath)
    $relative = [IO.Path]::GetRelativePath($root, $full)
    $canonical = $relative.Replace('\', '/')
    if ([IO.Path]::IsPathRooted($relative) -or
        $canonical -ceq '.' -or
        $canonical -ceq '..' -or
        $canonical.StartsWith('../', [StringComparison]::Ordinal)) {
        throw "$Description 不在允许根目录内：$full；根目录：$root。"
    }

    return $canonical
}

function Assert-PathInsideRoot {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory = $true)]
        [string]$CandidatePath,

        [Parameter(Mandatory = $true)]
        [string]$RootPath,

        [Parameter(Mandatory = $true)]
        [string]$Description
    )

    $candidate = [IO.Path]::GetFullPath($CandidatePath)
    [void](Get-SafeRelativePath `
            -RootPath $RootPath `
            -FullPath $candidate `
            -Description $Description)
    return $candidate
}

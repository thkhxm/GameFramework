[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet(
        'development-windows',
        'release-windows',
        'development-android',
        'release-android',
        'release-ios',
        'webgl-minigame')]
    [string]$ProfileId,

    [Parameter(Mandatory = $true)]
    [ValidateRange(1, 99)]
    [int]$RequiredNodeMajor,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9._-]{0,127}$')]
    [string]$PackageVersion,

    [Parameter(Mandatory = $true)]
    [ValidatePattern('^[0-9a-f]{40}$')]
    [string]$ExpectedSourceRevision,

    [switch]$RunNuGetCleanRestore,

    [switch]$RunNetworkIntegration,

    [switch]$RunStage7WindowsPlayerCapture,

    [switch]$RunStage3SamePlayerDemo,

    [switch]$CleanAndroidInstall,

    [switch]$SkipArchive,

    [switch]$ArchiveExistingBuild,

    [switch]$RequireComplete,

    [switch]$RequirePlatformSmoke,

    [Parameter(Mandatory = $true)]
    [ValidateSet('Complete', 'Partial')]
    [string]$ExpectedCompletion
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest

$workflowGateScript = Join-Path $PSScriptRoot 'FrameworkWorkflowGate.ps1'
if (-not (Test-Path -LiteralPath $workflowGateScript -PathType Leaf)) {
    throw "缺少工作流门禁实现：$workflowGateScript。"
}
. $workflowGateScript

Invoke-FrameworkWorkflowGate @PSBoundParameters

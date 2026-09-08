[CmdletBinding()]
param(
    [string]$PackageRoot = (Split-Path -Parent $PSScriptRoot)
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Assert-Condition {
    param(
        [bool]$Condition,
        [string]$Message
    )

    if (-not $Condition) {
        throw $Message
    }
}

function Read-RequiredText {
    param([string]$RelativePath)

    $path = Join-Path $PackageRoot $RelativePath
    Assert-Condition (Test-Path -LiteralPath $path -PathType Leaf) "缺少必需文件：$RelativePath"
    return Get-Content -LiteralPath $path -Raw
}

$packageJson = Read-RequiredText 'package.json' | ConvertFrom-Json
Assert-Condition ($packageJson.name -eq 'com.tgf.sdk.authentication.apple') 'package.json 的包标识不正确。'

$requiredFiles = @(
    'Runtime/Protocol/AppleAuthenticationProtocol.cs',
    'Runtime/iOS/AppleAuthenticationAdapter.cs',
    'Runtime/iOS/AppleAuthenticationAdapterFactory.cs',
    'Runtime/iOS/AppleNativeBridge.cs',
    'Plugins/iOS/TGFAppleSignInBridge.mm',
    'Editor/AppleSdkLockProof.cs',
    'Editor/AppleAuthenticationXcodePostprocessor.cs'
)
foreach ($relativePath in $requiredFiles) {
    [void](Read-RequiredText $relativePath)
}

$runtimeAsmdef = Read-RequiredText 'Runtime/iOS/TGF.Game.SDK.Authentication.Apple.AOT.asmdef' | ConvertFrom-Json
$runtimePlatforms = @($runtimeAsmdef.includePlatforms | Sort-Object)
Assert-Condition `
    ($runtimePlatforms.Count -eq 2 -and
        $runtimePlatforms[0] -eq 'Editor' -and
        $runtimePlatforms[1] -eq 'iOS') `
    '运行时 adapter 必须只在 Editor 编译验证与 iOS Player 中装配。'
Assert-Condition ($runtimeAsmdef.autoReferenced -eq $false) '运行时 adapter 不得自动引用。'

$adapter = Read-RequiredText 'Runtime/iOS/AppleAuthenticationAdapter.cs'
foreach ($marker in @(
    'MonoPInvokeCallback',
    'NativeCompletionDelegate',
    'AttachExternalCancellation',
    'RequestNativeCancellation',
    'RetireCancelledTransactionAfterGraceAsync',
    'AuthenticationCredentialKind.IdentityToken',
    'AuthenticationCredentialKind.AuthorizationCode',
    'AppleNativeBridge.IsSupported',
    'response.State',
    'transaction.ExpectedState'
)) {
    Assert-Condition ($adapter.Contains($marker)) "adapter 缺少必要的桥接或终态约束：$marker"
}
Assert-Condition (-not $adapter.Contains('Debug.Log')) 'adapter 不得记录凭据或认证结果。'
Assert-Condition (-not $adapter.Contains('SessionId')) 'adapter 不得伪造游戏 Session。'

$factory = Read-RequiredText 'Runtime/iOS/AppleAuthenticationAdapterFactory.cs'
Assert-Condition ($factory.Contains('AppleAuthenticationAdapterFactory')) '缺少 AppleAuthenticationAdapterFactory。'
Assert-Condition ($factory.Contains('new AppleAuthenticationAdapter')) '工厂必须直接构造 Apple adapter。'

$bridge = Read-RequiredText 'Plugins/iOS/TGFAppleSignInBridge.mm'
foreach ($marker in @(
    '#import <AuthenticationServices/AuthenticationServices.h>',
    'extern "C"',
    'TGFAppleSignIn_Begin',
    'TGFAppleSignIn_Cancel',
    'TGFAppleSignIn_Free',
    'TGFAppleSignIn_IsSupported',
    'ASAuthorizationAppleIDCredential',
    'dispatch_after',
    'transaction.completed',
    'credential.state',
    'TGFFallbackFailurePayload'
)) {
    Assert-Condition ($bridge.Contains($marker)) "原生桥缺少必要约束：$marker"
}
Assert-Condition (-not $bridge.Contains('UnitySendMessage')) '原生桥不得使用 UnitySendMessage。'
Assert-Condition (-not $bridge.Contains('NSLog')) '原生桥不得记录凭据或原生错误。'

$postprocessor = Read-RequiredText 'Editor/AppleAuthenticationXcodePostprocessor.cs'
foreach ($marker in @(
    'AuthenticationServices.framework',
    'CODE_SIGN_ENTITLEMENTS',
    'com.apple.developer.applesignin',
    'GetUnityMainTargetGuid',
    'GetUnityFrameworkTargetGuid',
    'TGFAppleSignInBridge.mm',
    'VerifyPostprocessResult'
)) {
    Assert-Condition ($postprocessor.Contains($marker)) "Xcode 后处理器缺少必要约束：$marker"
}

$selectedLock = Read-RequiredText 'Tests/Fixtures/apple-selected.sdk-lock.json' | ConvertFrom-Json
$unselectedLock = Read-RequiredText 'Tests/Fixtures/apple-unselected.sdk-lock.json' | ConvertFrom-Json
Assert-Condition ($selectedLock.target -eq 'ios') '选中 fixture 必须为 iOS。'
Assert-Condition (@($selectedLock.nodes | Where-Object { $_.id -eq 'sdk.authentication.apple' }).Count -eq 1) '选中 fixture 必须唯一包含 Apple 节点。'
Assert-Condition (@($unselectedLock.nodes | Where-Object { $_.id -eq 'sdk.authentication.apple' }).Count -eq 0) '未选 fixture 不得包含 Apple 节点。'

$selectedProjectFixture = Read-RequiredText 'Tests/Fixtures/Xcode/selected-project.pbxproj.fixture'
$selectedEntitlementFixture = Read-RequiredText 'Tests/Fixtures/Xcode/selected-entitlements.plist.fixture'
$unselectedProjectFixture = Read-RequiredText 'Tests/Fixtures/Xcode/unselected-project.pbxproj.fixture'
foreach ($marker in @('TGFAppleSignInBridge.mm', 'AuthenticationServices.framework', 'CODE_SIGN_ENTITLEMENTS')) {
    Assert-Condition ($selectedProjectFixture.Contains($marker)) "选中 Xcode fixture 缺少：$marker"
}
Assert-Condition ($selectedEntitlementFixture.Contains('com.apple.developer.applesignin')) '选中 entitlement fixture 缺少 Apple 键。'
Assert-Condition ($selectedEntitlementFixture.Contains('<string>Default</string>')) '选中 entitlement fixture 缺少 Default 值。'
foreach ($forbiddenMarker in @('TGFAppleSignInBridge.mm', 'AuthenticationServices.framework', 'com.apple.developer.applesignin')) {
    Assert-Condition (-not $unselectedProjectFixture.Contains($forbiddenMarker)) "未选 Xcode fixture 不得包含：$forbiddenMarker"
}

Write-Output 'APPLE_AUTHENTICATION_PACKAGE_SELF_VALIDATION_PASS'

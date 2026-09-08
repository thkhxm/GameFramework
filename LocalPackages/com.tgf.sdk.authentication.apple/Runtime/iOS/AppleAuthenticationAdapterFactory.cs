using System;
using TGF.Game.Foundation;

namespace TGF.Game.SDK.Authentication.Apple
{
    /// <summary>
    /// Apple 授权界面可显式请求的资料范围；默认最小化，不隐式请求个人资料。
    /// </summary>
    public sealed class AppleAuthenticationOptions
    {
        public static readonly AppleAuthenticationOptions Minimal =
            new AppleAuthenticationOptions(false, false);

        public AppleAuthenticationOptions(bool requestEmail, bool requestFullName)
        {
            RequestEmail = requestEmail;
            RequestFullName = requestFullName;
        }

        public bool RequestEmail { get; }

        public bool RequestFullName { get; }
    }

    /// <summary>
    /// 由生成的 Composition 直接调用的 Apple 认证 adapter 工厂，不进行反射扫描。
    /// </summary>
    public static class AppleAuthenticationAdapterFactory
    {
        public static IAuthenticationProviderAdapter Create(AppleAuthenticationOptions options)
        {
            if (options == null)
            {
                throw new ArgumentNullException(nameof(options));
            }

            return new AppleAuthenticationAdapter(options);
        }
    }
}

using System;
using TGF.Game.Network.Contracts;
using UnityEngine;

namespace TGF.Game.Network.Transport
{
    /// <summary>
    /// 平台登录层注册正式凭据提供器。产品协议在实际认证时读取当前注册值。
    /// </summary>
    public static class TgfRuntimeCredentialProviderRegistry
    {
        private static readonly object sync = new object();
        private static ITgfCredentialProvider provider;

        public static IDisposable Register(ITgfCredentialProvider credentialProvider)
        {
            if (credentialProvider == null)
            {
                throw new ArgumentNullException(nameof(credentialProvider));
            }

            lock (sync)
            {
                if (provider != null && !ReferenceEquals(provider, credentialProvider))
                {
                    throw new InvalidOperationException("TGF 运行时凭据提供器已注册。");
                }

                provider = credentialProvider;
                return new Registration(credentialProvider);
            }
        }

        internal static bool TryResolve(out ITgfCredentialProvider credentialProvider)
        {
            lock (sync)
            {
                credentialProvider = provider;
                return credentialProvider != null;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForRuntime()
        {
            lock (sync)
            {
                provider = null;
            }
        }

        private sealed class Registration : IDisposable
        {
            private ITgfCredentialProvider registered;

            public Registration(ITgfCredentialProvider registered)
            {
                this.registered = registered;
            }

            public void Dispose()
            {
                lock (sync)
                {
                    if (ReferenceEquals(provider, registered))
                    {
                        provider = null;
                    }

                    registered = null;
                }
            }
        }
    }
}

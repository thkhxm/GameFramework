using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Resource
{
    /// <summary>
    /// ConfigPackage 与 ContentPackage 的受控远端发布请求。
    /// ConfigPackage 的数据身份必须同时提供，普通资源包只允许指定目标包版本。
    /// </summary>
    public sealed class RemoteConfigContentUpdateRequest
    {
        public RemoteConfigContentUpdateRequest(
            RemoteConfigPackageExpectation config,
            string contentPackageVersion)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            if (string.IsNullOrWhiteSpace(contentPackageVersion))
            {
                throw new ArgumentException("远端 ContentPackage 版本不能为空。", nameof(contentPackageVersion));
            }

            ContentPackageVersion = contentPackageVersion.Trim();
        }

        public RemoteConfigPackageExpectation Config { get; }

        public string ContentPackageVersion { get; }
    }

    /// <summary>
    /// ConfigPackage 与 ContentPackage 同时成功后的不可变结果。
    /// </summary>
    public sealed class RemoteConfigContentUpdateResult
    {
        public RemoteConfigContentUpdateResult(
            RemoteConfigPackageRefreshResult config,
            string contentPackageVersion,
            BuildIdentity identity)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            ContentPackageVersion = contentPackageVersion ?? string.Empty;
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
        }

        public RemoteConfigPackageRefreshResult Config { get; }

        public string ContentPackageVersion { get; }

        public BuildIdentity Identity { get; }
    }

    /// <summary>
    /// 稳定 AOT 边界：只允许通过事务同时激活 ConfigPackage、ContentPackage 和配置身份。
    /// </summary>
    public interface IRemoteConfigContentUpdateService
    {
        UniTask<RemoteConfigContentUpdateResult> ApplyAsync(
            RemoteConfigContentUpdateRequest request,
            CancellationToken token);
    }

    /// <summary>
    /// 事务协调器不暴露抑制身份发布的资源接口。
    /// 它把配置校验和身份发布交给 YooAssetResourceService 所持有的同一全局资源写门禁执行。
    /// </summary>
    public sealed class RemoteConfigContentUpdateCoordinator : IRemoteConfigContentUpdateService
    {
        private readonly IConfigContentPackageTransactionHost transactionHost;
        private readonly YooAssetConfigService config;
        private readonly IBuildIdentityProvider identityProvider;
        private readonly ILogService log;

        /// <summary>
        /// 生产调用只能传入真实 YooAssetResourceService，外部程序集不能获得内部事务主机。
        /// </summary>
        public RemoteConfigContentUpdateCoordinator(
            YooAssetResourceService resources,
            YooAssetConfigService config)
            : this(
                VerifyAndGetProductionTransactionHost(resources, config),
                config,
                resources.Log)
        {
        }

        /// <summary>
        /// 仅供 Resource 程序集测试以可控主机验证事务、账本恢复与并发门禁。
        /// </summary>
        internal RemoteConfigContentUpdateCoordinator(
            IConfigContentPackageTransactionHost transactionHost,
            YooAssetConfigService config)
            : this(transactionHost, config, null)
        {
        }

        /// <summary>
        /// 仅供 Resource 程序集测试验证成功事务的结构化完成事件。
        /// </summary>
        internal RemoteConfigContentUpdateCoordinator(
            IConfigContentPackageTransactionHost transactionHost,
            YooAssetConfigService config,
            ILogService log)
        {
            this.transactionHost = transactionHost
                ?? throw new ArgumentNullException(nameof(transactionHost));
            this.config = config ?? throw new ArgumentNullException(nameof(config));
            identityProvider = config.IdentityProvider
                ?? throw new ArgumentException(
                    "远端配置与普通资源事务必须绑定 IBuildIdentityProvider。",
                    nameof(config));
            this.log = log;
        }

        public async UniTask<RemoteConfigContentUpdateResult> ApplyAsync(
            RemoteConfigContentUpdateRequest request,
            CancellationToken token)
        {
            if (request == null)
            {
                throw new ArgumentNullException(nameof(request));
            }

            YooAssetConfigService.ConfigTransactionBaseline configBaseline = null;
            BuildIdentity identityBaseline = null;
            RemoteConfigContentUpdateResult result =
                await transactionHost.ExecuteConfigContentTransactionAsync(
                new[]
                {
                    new PackageUpdateRequest(
                        ResourcePackageId.Config,
                        request.Config.PackageVersion),
                    new PackageUpdateRequest(
                        ResourcePackageId.Content,
                        request.ContentPackageVersion),
                },
                (context, cancellationToken) =>
                {
                    configBaseline = config.CaptureTransactionBaseline();
                    identityBaseline = identityProvider.Current;
                    VerifyTransactionStart(context, configBaseline, identityBaseline);
                    return UniTask.CompletedTask;
                },
                async (context, cancellationToken) =>
                {
                    RemoteConfigPackageRefreshResult refreshed =
                        await config.RefreshForTransactionAsync(request.Config, cancellationToken);
                    BuildIdentity identity = identityProvider.UpdateVersions(
                        resourceVersion: context.ResourceIdentityVersion,
                        configVersion: refreshed.DataVersion,
                        configContentSha256: refreshed.ContentSha256);
                    VerifyPublishedIdentity(identity, context.ResourceIdentityVersion, refreshed);
                    return new RemoteConfigContentUpdateResult(
                        refreshed,
                        request.ContentPackageVersion,
                        identity);
                },
                (context, cancellationToken) =>
                {
                    if (configBaseline == null || identityBaseline == null)
                    {
                        throw new InvalidOperationException(
                            "事务尚未捕获配置或构建身份基线，拒绝伪造恢复。");
                    }

                    config.RestoreTransactionBaseline(configBaseline);
                    VerifyBaselineIdentity(identityBaseline);
                    return UniTask.CompletedTask;
                },
                token);
            log?.Information(
                "Resource.ConfigContentTransaction",
                "ConfigContentTransactionSucceeded",
                "ConfigPackage 与 ContentPackage 已完成校验、配置发布与构建身份一次性提交；"
                + $"resourceVersion={result.Identity.ResourceVersion}；"
                + $"configVersion={result.Config.DataVersion}；"
                + $"contentPackageVersion={result.ContentPackageVersion}。");
            return result;
        }

        private static IConfigContentPackageTransactionHost
            VerifyAndGetProductionTransactionHost(
                YooAssetResourceService resources,
                YooAssetConfigService config)
        {
            if (resources == null)
            {
                throw new ArgumentNullException(nameof(resources));
            }

            if (config == null)
            {
                throw new ArgumentNullException(nameof(config));
            }

            if (!ReferenceEquals(config.ResourceService, resources))
            {
                throw new ArgumentException(
                    "远端配置与普通资源事务必须绑定同一个 YooAssetResourceService。",
                    nameof(config));
            }

            if (config.IdentityProvider == null
                || !ReferenceEquals(config.IdentityProvider, resources.IdentityProvider))
            {
                throw new ArgumentException(
                    "远端配置与普通资源事务必须绑定同一个 IBuildIdentityProvider。",
                    nameof(config));
            }

            return resources.ConfigContentTransactionHost;
        }

        private static void VerifyTransactionStart(
            ConfigContentResourceTransactionContext context,
            YooAssetConfigService.ConfigTransactionBaseline configBaseline,
            BuildIdentity identityBaseline)
        {
            if (context == null
                || configBaseline == null
                || identityBaseline == null
                || !string.Equals(
                    identityBaseline.ResourceVersion,
                    context.BaselineResourceIdentityVersion,
                    StringComparison.Ordinal)
                || !string.Equals(
                    identityBaseline.ConfigVersion,
                    configBaseline.DataVersion,
                    StringComparison.Ordinal)
                || !string.Equals(
                    identityBaseline.ConfigContentSha256,
                    configBaseline.ContentSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "远端更新事务起点的资源账本、配置快照或构建身份不一致，拒绝继续。");
            }
        }

        private void VerifyBaselineIdentity(BuildIdentity baseline)
        {
            BuildIdentity current = identityProvider.Current;
            if (current == null
                || !string.Equals(current.ResourceVersion, baseline.ResourceVersion, StringComparison.Ordinal)
                || !string.Equals(current.ConfigVersion, baseline.ConfigVersion, StringComparison.Ordinal)
                || !string.Equals(
                    current.ConfigContentSha256,
                    baseline.ConfigContentSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "远端更新失败路径意外发布了构建身份，拒绝掩盖不一致状态。");
            }
        }

        private static void VerifyPublishedIdentity(
            BuildIdentity identity,
            string resourceVersion,
            RemoteConfigPackageRefreshResult refreshed)
        {
            if (identity == null
                || !string.Equals(identity.ResourceVersion, resourceVersion, StringComparison.Ordinal)
                || !string.Equals(identity.ConfigVersion, refreshed.DataVersion, StringComparison.Ordinal)
                || !string.Equals(
                    identity.ConfigContentSha256,
                    refreshed.ContentSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "ConfigPackage 与 ContentPackage 事务未能一次性发布正确构建身份。");
            }
        }
    }
}

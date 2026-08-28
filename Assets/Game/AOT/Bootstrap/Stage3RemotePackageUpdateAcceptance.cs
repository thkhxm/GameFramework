using System;
using System.IO;
using System.Text;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using TGF.Game.Resource;
using UnityEngine;

namespace TGF.Game.Bootstrap
{
    /// <summary>
    /// 阶段三同一 Player 的 ConfigPackage 与 ContentPackage 远端更新验收。
    /// 仅在显式命令行参数存在时运行；基线启动、远端原子激活、配置解析和普通资源读取缺一不可。
    /// </summary>
    public static class Stage3RemotePackageUpdateAcceptance
    {
        private const string ConfigPackageVersionArgument =
            "-stage3RemoteConfigPackageVersion";
        private const string ContentPackageVersionArgument =
            "-stage3RemoteContentPackageVersion";
        private const string ConfigDataVersionArgument =
            "-stage3RemoteConfigDataVersion";
        private const string ConfigContentHashArgument =
            "-stage3RemoteConfigContentSha256";
        private const string ExpectedMarkerArgument =
            "-stage3RemoteContentMarker";
        private const string ExpectedStarterItemCountArgument =
            "-stage3RemoteStarterItemCount";
        private const string ReadyPathArgument =
            "-stage3RemoteUpdateReady";
        private const string ProceedPathArgument =
            "-stage3RemoteUpdateProceed";
        private const string ResultPathArgument =
            "-stage3RemoteUpdateResult";

        public const string AcceptedMarker = "[STAGE3_REMOTE_CONFIG_CONTENT_UPDATE_ACCEPTED]";
        public const string RejectedMarker = "[STAGE3_REMOTE_CONFIG_CONTENT_UPDATE_REJECTED]";

        public static bool IsRequested =>
            !string.IsNullOrWhiteSpace(GetArgument(ConfigPackageVersionArgument));

        public static async UniTask TryCompleteAsync(
            BootstrapCompositionRoot root,
            BootstrapRunResult bootstrapResult,
            CancellationToken token)
        {
            string resultPath = GetArgument(ResultPathArgument);
            YooAssetResourceService resources = null;
            RemoteConfigContentUpdateCoordinator coordinator = null;

            try
            {
                var request = ReadRequest();
                if (root == null || bootstrapResult == null || !bootstrapResult.Succeeded)
                {
                    throw new InvalidOperationException("Bootstrap 未成功完成，不能执行远端配置与普通资源更新验收。");
                }

                resources = root.Context.Resources as YooAssetResourceService
                    ?? throw new InvalidOperationException(
                        "阶段三远端更新验收要求 YooAssetResourceService 实例。");
                var config = root.Context.Config as YooAssetConfigService
                    ?? throw new InvalidOperationException(
                        "阶段三远端更新验收要求 YooAssetConfigService 实例。");
                coordinator = new RemoteConfigContentUpdateCoordinator(
                    resources,
                    config);
                if (!(root.HotUpdate?.Entry is IHotUpdateConfigRefreshProbe configProbe))
                {
                    throw new InvalidOperationException(
                        "热更新入口未实现当前 GameConfigCatalog 读取契约。");
                }

                WriteReadyFile(request.ReadyPath);
                await WaitForProceedFileAsync(request.ProceedPath, token);

                RemoteConfigContentUpdateResult update = await coordinator.ApplyAsync(
                    new RemoteConfigContentUpdateRequest(
                        new RemoteConfigPackageExpectation(
                            request.ConfigPackageVersion,
                            request.ConfigDataVersion,
                            request.ConfigContentSha256),
                        request.ContentPackageVersion),
                    token);
                RemoteConfigPackageRefreshResult refreshed = update.Config;

                HotUpdateConfigCatalogSnapshot catalog =
                    await configProbe.ReadCurrentConfigCatalogAsync(token);
                if (!string.Equals(
                        catalog.DataVersion,
                        request.ConfigDataVersion,
                        StringComparison.Ordinal)
                    || catalog.StarterItemCount != request.ExpectedStarterItemCount)
                {
                    throw new InvalidDataException(
                        "实际 GameConfigCatalog 未读取到远端 ConfigPackage 的预期版本或初始道具数量。");
                }

                string contentMarker = await ReadContentMarkerAsync(root.Context.Resources, token);
                if (!string.Equals(
                        contentMarker,
                        request.ExpectedContentMarker,
                        StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        "实际 ContentPackage 普通资源标记与远端预期不一致。");
                }

                BuildIdentity currentIdentity = update.Identity;
                if (!string.Equals(
                        currentIdentity.ConfigVersion,
                        refreshed.DataVersion,
                        StringComparison.Ordinal)
                    || !string.Equals(
                        currentIdentity.ConfigContentSha256,
                        refreshed.ContentSha256,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        "远端 ConfigPackage 已刷新，但 IBuildIdentityProvider 未发布实际配置身份。");
                }

                Complete(
                    resultPath,
                    true,
                    request,
                    catalog,
                    contentMarker,
                    currentIdentity,
                    string.Empty);
            }
            catch (Exception exception)
            {
                Complete(
                    resultPath,
                    false,
                    null,
                    default,
                    string.Empty,
                    root?.Log?.Identity,
                    exception.ToString());
            }
        }

        private static async UniTask<string> ReadContentMarkerAsync(
            IResourceService resources,
            CancellationToken token)
        {
            using (AssetLease<TextAsset> lease = await resources.LoadAssetAsync<TextAsset>(
                       new AssetId("content:PackageMarker"),
                       token))
            {
                if (lease.Asset == null)
                {
                    throw new InvalidDataException("ContentPackage 未返回普通资源标记。");
                }

                return lease.Asset.text?.Trim() ?? string.Empty;
            }
        }

        private static async UniTask WaitForProceedFileAsync(
            string proceedPath,
            CancellationToken token)
        {
            var deadline = Time.realtimeSinceStartup + 90f;
            while (!File.Exists(proceedPath))
            {
                token.ThrowIfCancellationRequested();
                if (Time.realtimeSinceStartup >= deadline)
                {
                    throw new TimeoutException("等待远端 ConfigPackage 与 ContentPackage 切换确认超时。");
                }

                await UniTask.Delay(100, cancellationToken: token);
            }
        }

        private static void WriteReadyFile(string readyPath)
        {
            string absolute = RequireResultPath(readyPath, ReadyPathArgument);
            string directory = Path.GetDirectoryName(absolute);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("远端更新就绪文件缺少父目录。");
            }

            Directory.CreateDirectory(directory);
            File.WriteAllText(
                absolute,
                "[STAGE3_REMOTE_UPDATE_BASELINE_READY]" + Environment.NewLine,
                new UTF8Encoding(false));
        }

        private static RemoteUpdateRequest ReadRequest()
        {
            string configHash = RequireArgument(ConfigContentHashArgument);
            if (!Sha256Utility.IsValidHex(configHash))
            {
                throw new InvalidDataException("远端 ConfigPackage 内容哈希格式无效。");
            }

            string starterItemCountValue =
                RequireArgument(ExpectedStarterItemCountArgument);
            if (!int.TryParse(starterItemCountValue, out var starterItemCount)
                || starterItemCount <= 0)
            {
                throw new InvalidDataException("远端初始道具数量参数无效。");
            }

            return new RemoteUpdateRequest(
                RequireArgument(ConfigPackageVersionArgument),
                RequireArgument(ContentPackageVersionArgument),
                RequireArgument(ConfigDataVersionArgument),
                configHash,
                RequireArgument(ExpectedMarkerArgument),
                starterItemCount,
                RequireResultPath(RequireArgument(ReadyPathArgument), ReadyPathArgument),
                RequireResultPath(RequireArgument(ProceedPathArgument), ProceedPathArgument));
        }

        private static string RequireArgument(string name)
        {
            string value = GetArgument(name);
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException($"缺少阶段三远端更新参数：{name}。");
            }

            return value.Trim();
        }

        private static string RequireResultPath(string value, string argumentName)
        {
            string absolute = Path.GetFullPath(value);
            if (string.IsNullOrWhiteSpace(absolute)
                || string.Equals(
                    absolute,
                    Path.GetPathRoot(absolute),
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException(
                    $"阶段三远端更新路径不合法：{argumentName}。",
                    argumentName);
            }

            return absolute;
        }

        private static void Complete(
            string resultPath,
            bool succeeded,
            RemoteUpdateRequest request,
            HotUpdateConfigCatalogSnapshot catalog,
            string contentMarker,
            BuildIdentity identity,
            string error)
        {
            string marker = succeeded ? AcceptedMarker : RejectedMarker;
            string message =
                marker + Environment.NewLine
                + "configPackageVersion=" + (request?.ConfigPackageVersion ?? string.Empty)
                + Environment.NewLine
                + "contentPackageVersion=" + (request?.ContentPackageVersion ?? string.Empty)
                + Environment.NewLine
                + "configDataVersion=" + catalog.DataVersion
                + Environment.NewLine
                + "configContentSha256=" + (identity?.ConfigContentSha256 ?? string.Empty)
                + Environment.NewLine
                + "starterItemCount=" + catalog.StarterItemCount
                + Environment.NewLine
                + "contentMarker=" + (contentMarker ?? string.Empty)
                + Environment.NewLine
                + "resourceVersion=" + (identity?.ResourceVersion ?? string.Empty)
                + Environment.NewLine
                + "codeVersion=" + (identity?.CodeVersion ?? string.Empty)
                + Environment.NewLine
                + "error=" + (error ?? string.Empty)
                + Environment.NewLine;
            if (!string.IsNullOrWhiteSpace(resultPath))
            {
                string absolute = RequireResultPath(resultPath, ResultPathArgument);
                string directory = Path.GetDirectoryName(absolute);
                if (!string.IsNullOrWhiteSpace(directory))
                {
                    Directory.CreateDirectory(directory);
                }

                File.WriteAllText(absolute, message, new UTF8Encoding(false));
            }

            if (succeeded)
            {
                Debug.Log(message);
            }
            else
            {
                Debug.LogError(message);
            }

            FrameworkApplicationLifetime.RequestQuit(succeeded ? 0 : 42);
        }

        private static string GetArgument(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], name, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return string.Empty;
        }

        private sealed class RemoteUpdateRequest
        {
            public RemoteUpdateRequest(
                string configPackageVersion,
                string contentPackageVersion,
                string configDataVersion,
                string configContentSha256,
                string expectedContentMarker,
                int expectedStarterItemCount,
                string readyPath,
                string proceedPath)
            {
                ConfigPackageVersion = configPackageVersion;
                ContentPackageVersion = contentPackageVersion;
                ConfigDataVersion = configDataVersion;
                ConfigContentSha256 = configContentSha256;
                ExpectedContentMarker = expectedContentMarker;
                ExpectedStarterItemCount = expectedStarterItemCount;
                ReadyPath = readyPath;
                ProceedPath = proceedPath;
            }

            public string ConfigPackageVersion { get; }

            public string ContentPackageVersion { get; }

            public string ConfigDataVersion { get; }

            public string ConfigContentSha256 { get; }

            public string ExpectedContentMarker { get; }

            public int ExpectedStarterItemCount { get; }

            public string ReadyPath { get; }

            public string ProceedPath { get; }
        }
    }
}

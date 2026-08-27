using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;
using UnityEngine.Localization.Tables;

namespace TGF.Game.Localization
{
    /// <summary>
    /// 通过资源租约加载 Unity Localization StringTable，不直接调用 Addressables。
    /// </summary>
    public sealed class YooStringTableLocalizationService : ILocalizationService
    {
        private readonly SemaphoreSlim localeGate = new SemaphoreSlim(1, 1);
        private readonly IResourceService resources;
        private readonly ILogService log;
        private readonly LocalizationTableCatalog catalog;
        private readonly string defaultLocale;
        private AssetLease<StringTable> currentTableLease;
        private LocalizationTableRoute currentRoute;

        public YooStringTableLocalizationService(
            IResourceService resources,
            ILogService log,
            LocalizationTableCatalog catalog,
            string defaultLocale)
        {
            this.resources = resources ?? throw new ArgumentNullException(nameof(resources));
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            if (string.IsNullOrWhiteSpace(defaultLocale))
            {
                throw new ArgumentException("默认语言代码不能为空。", nameof(defaultLocale));
            }

            this.defaultLocale = defaultLocale;
        }

        public bool IsInitialized { get; private set; }

        public string CurrentLocale => currentRoute?.LocaleCode ?? string.Empty;

        public async UniTask InitializeAsync(CancellationToken token)
        {
            if (IsInitialized)
            {
                return;
            }

            await localeGate.WaitAsync(token);
            try
            {
                if (IsInitialized)
                {
                    return;
                }

                await LoadAndSwapAsync(defaultLocale, token);
                IsInitialized = true;
            }
            finally
            {
                localeGate.Release();
            }
        }

        public string GetText(string key)
        {
            return GetText(key, Array.Empty<object>());
        }

        public string GetText(string key, params object[] arguments)
        {
            EnsureInitialized("Localization.GetText");
            if (string.IsNullOrWhiteSpace(key))
            {
                throw new FrameworkOperationException(
                    "Localization.GetText",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Validation,
                        FrameworkErrorCode.InvalidArgument,
                        "本地化键不能为空。"));
            }

            var entry = currentTableLease.Asset.GetEntry(key);
            if (entry == null)
            {
                log.Warning("Localization", "Localization.MissingKey", $"缺少本地化键：{key}。");
                return key;
            }

            var culture = TryGetCulture(currentRoute.SourceLocaleCode);
            var values = arguments == null
                ? Array.Empty<object>()
                : (IList<object>)arguments;
            var localized = entry.GetLocalizedString(culture, values, null) ?? string.Empty;
            return PseudoLocalizationFormatter.Transform(localized, currentRoute.PseudoMode);
        }

        public async UniTask SetLocaleAsync(string localeCode, CancellationToken token)
        {
            EnsureInitialized("Localization.SetLocale");
            await localeGate.WaitAsync(token);
            try
            {
                if (string.Equals(CurrentLocale, localeCode, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                await LoadAndSwapAsync(localeCode, token);
            }
            finally
            {
                localeGate.Release();
            }
        }

        public async UniTask ShutdownAsync(CancellationToken token)
        {
            await localeGate.WaitAsync(token);
            try
            {
                currentTableLease?.Dispose();
                currentTableLease = null;
                currentRoute = null;
                IsInitialized = false;
            }
            finally
            {
                localeGate.Release();
            }
        }

        private async UniTask LoadAndSwapAsync(string localeCode, CancellationToken token)
        {
            if (!catalog.TryGet(localeCode, out var route))
            {
                throw new FrameworkOperationException(
                    "Localization.SetLocale",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Localization,
                        FrameworkErrorCode.LocaleUnavailable,
                        $"语言 {localeCode} 不在可用语言目录中。"));
            }

            AssetLease<StringTable> nextLease = null;
            var adopted = false;
            try
            {
                nextLease = await resources.LoadAssetAsync<StringTable>(route.TableAssetId, token);
                token.ThrowIfCancellationRequested();
                var tableLocale = nextLease.Asset.LocaleIdentifier.Code;
                if (!string.Equals(tableLocale, route.SourceLocaleCode, StringComparison.OrdinalIgnoreCase))
                {
                    throw new FrameworkOperationException(
                        "Localization.SetLocale",
                        new FrameworkFailure(
                            FrameworkErrorCategory.Localization,
                            FrameworkErrorCode.LocaleUnavailable,
                            $"语言表 {route.TableAssetId} 标记为 {tableLocale}，与目录声明 {route.SourceLocaleCode} 不一致。"));
                }

                var previous = currentTableLease;
                currentTableLease = nextLease;
                currentRoute = route;
                adopted = true;
                previous?.Dispose();
                log.Information("Localization", "Localization.LocaleChanged", $"当前语言已切换为 {route.LocaleCode}。");
            }
            finally
            {
                if (!adopted)
                {
                    nextLease?.Dispose();
                }
            }
        }

        private void EnsureInitialized(string operation)
        {
            if (!IsInitialized || currentTableLease == null || currentTableLease.IsReleased)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "YooAsset 本地化服务尚未初始化。"));
            }
        }

        private static CultureInfo TryGetCulture(string localeCode)
        {
            try
            {
                return CultureInfo.GetCultureInfo(localeCode);
            }
            catch (CultureNotFoundException)
            {
                return CultureInfo.InvariantCulture;
            }
        }
    }
}

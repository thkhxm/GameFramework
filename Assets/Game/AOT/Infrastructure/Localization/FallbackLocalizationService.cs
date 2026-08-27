using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Cysharp.Threading.Tasks;
using TGF.Game.Contracts;
using TGF.Game.Foundation;

namespace TGF.Game.Localization
{
    /// <summary>
    /// 默认语言随包可用的字典回退实现，用于资源系统不可用时的最小诊断路径。
    /// </summary>
    public sealed class FallbackLocalizationService : ILocalizationService
    {
        private readonly Dictionary<string, Dictionary<string, string>> locales =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        private readonly ILogService log;
        private readonly string defaultLocale;

        public FallbackLocalizationService(ILogService log, string defaultLocale)
        {
            this.log = log ?? throw new ArgumentNullException(nameof(log));
            this.defaultLocale = string.IsNullOrWhiteSpace(defaultLocale) ? "en-US" : defaultLocale;
            CurrentLocale = this.defaultLocale;
        }

        public string CurrentLocale { get; private set; }

        public bool IsInitialized { get; private set; }

        public void RegisterLocale(string localeCode, IReadOnlyDictionary<string, string> entries)
        {
            if (string.IsNullOrWhiteSpace(localeCode))
            {
                throw new ArgumentException("语言代码不能为空。", nameof(localeCode));
            }

            if (entries == null)
            {
                throw new ArgumentNullException(nameof(entries));
            }

            if (IsInitialized)
            {
                throw new FrameworkOperationException(
                    "Localization.RegisterLocale",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.AlreadyInitialized,
                        "语言表必须在本地化服务初始化前注册。"));
            }

            locales[localeCode] = new Dictionary<string, string>(entries, StringComparer.Ordinal);
        }

        public UniTask InitializeAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!locales.ContainsKey(defaultLocale))
            {
                locales.Add(defaultLocale, new Dictionary<string, string>(StringComparer.Ordinal));
            }

            CurrentLocale = defaultLocale;
            IsInitialized = true;
            return UniTask.CompletedTask;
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
                throw new ArgumentException("本地化键不能为空。", nameof(key));
            }

            if (locales.TryGetValue(CurrentLocale, out var current)
                && current.TryGetValue(key, out var value))
            {
                return Format(value, CurrentLocale, arguments);
            }

            if (!string.Equals(CurrentLocale, defaultLocale, StringComparison.OrdinalIgnoreCase)
                && locales.TryGetValue(defaultLocale, out var fallback)
                && fallback.TryGetValue(key, out value))
            {
                return Format(value, defaultLocale, arguments);
            }

            log.Warning("Localization", "GetText", $"本地化键缺失：{key}。");
            return key;
        }

        public UniTask SetLocaleAsync(string localeCode, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            EnsureInitialized("Localization.SetLocale");
            if (string.IsNullOrWhiteSpace(localeCode) || !locales.ContainsKey(localeCode))
            {
                throw new FrameworkOperationException(
                    "Localization.SetLocale",
                    new FrameworkFailure(
                        FrameworkErrorCategory.Localization,
                        FrameworkErrorCode.LocaleUnavailable,
                        $"语言不可用：{localeCode ?? string.Empty}。"));
            }

            CurrentLocale = localeCode;
            return UniTask.CompletedTask;
        }

        public UniTask ShutdownAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            CurrentLocale = defaultLocale;
            IsInitialized = false;
            return UniTask.CompletedTask;
        }

        private void EnsureInitialized(string operation)
        {
            if (!IsInitialized)
            {
                throw new FrameworkOperationException(
                    operation,
                    new FrameworkFailure(
                        FrameworkErrorCategory.Lifecycle,
                        FrameworkErrorCode.NotInitialized,
                        "本地化服务尚未初始化。"));
            }
        }

        private static string Format(string value, string localeCode, object[] arguments)
        {
            if (arguments == null || arguments.Length == 0)
            {
                return value;
            }

            CultureInfo culture;
            try
            {
                culture = CultureInfo.GetCultureInfo(localeCode);
            }
            catch (CultureNotFoundException)
            {
                culture = CultureInfo.InvariantCulture;
            }

            return string.Format(culture, value, arguments);
        }
    }
}

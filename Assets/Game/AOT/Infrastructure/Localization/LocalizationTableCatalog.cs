using System;
using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.Localization
{
    public enum PseudoLocalizationMode
    {
        None = 0,
        AccentedExpanded = 1,
        RightToLeft = 2,
    }

    /// <summary>
    /// 把公开语言代码映射到 YooAsset 中的 Unity StringTable。
    /// </summary>
    public sealed class LocalizationTableRoute
    {
        public LocalizationTableRoute(
            string localeCode,
            string sourceLocaleCode,
            AssetId tableAssetId,
            PseudoLocalizationMode pseudoMode = PseudoLocalizationMode.None)
        {
            if (string.IsNullOrWhiteSpace(localeCode))
            {
                throw new ArgumentException("语言代码不能为空。", nameof(localeCode));
            }

            if (string.IsNullOrWhiteSpace(sourceLocaleCode))
            {
                throw new ArgumentException("语言表源语言代码不能为空。", nameof(sourceLocaleCode));
            }

            if (!tableAssetId.IsValid)
            {
                throw new ArgumentException("语言表资源标识不能为空。", nameof(tableAssetId));
            }

            LocaleCode = localeCode;
            SourceLocaleCode = sourceLocaleCode;
            TableAssetId = tableAssetId;
            PseudoMode = pseudoMode;
        }

        public string LocaleCode { get; }

        public string SourceLocaleCode { get; }

        public AssetId TableAssetId { get; }

        public PseudoLocalizationMode PseudoMode { get; }
    }

    /// <summary>
    /// 提供大小写不敏感、构造后只读的语言表路由。
    /// </summary>
    public sealed class LocalizationTableCatalog
    {
        private readonly Dictionary<string, LocalizationTableRoute> routes =
            new Dictionary<string, LocalizationTableRoute>(StringComparer.OrdinalIgnoreCase);

        public LocalizationTableCatalog(IEnumerable<LocalizationTableRoute> routes)
        {
            if (routes == null)
            {
                throw new ArgumentNullException(nameof(routes));
            }

            foreach (var route in routes)
            {
                if (route == null)
                {
                    throw new ArgumentException("语言表路由不能包含空项。", nameof(routes));
                }

                if (this.routes.ContainsKey(route.LocaleCode))
                {
                    throw new ArgumentException($"语言代码 {route.LocaleCode} 重复。", nameof(routes));
                }

                this.routes.Add(route.LocaleCode, route);
            }

            if (this.routes.Count == 0)
            {
                throw new ArgumentException("至少需要一条语言表路由。", nameof(routes));
            }
        }

        public bool TryGet(string localeCode, out LocalizationTableRoute route)
        {
            if (string.IsNullOrWhiteSpace(localeCode))
            {
                route = null;
                return false;
            }

            return routes.TryGetValue(localeCode, out route);
        }
    }
}

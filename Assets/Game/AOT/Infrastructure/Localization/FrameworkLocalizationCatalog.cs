using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.Localization
{
    /// <summary>
    /// 集中保存框架内置语言及其 YooAsset 地址，避免业务代码散落资源字符串。
    /// </summary>
    public static class FrameworkLocalizationCatalog
    {
        public const string DefaultLocaleCode = "zh-CN";
        public const string EnglishLocaleCode = "en";
        public const string AccentedPseudoLocaleCode = "qps-ploc";
        public const string RightToLeftPseudoLocaleCode = "qps-plocm";

        public const string ChineseTableAssetIdValue =
            "localization:Tables/zh-CN/Framework";
        public const string EnglishTableAssetIdValue =
            "localization:Tables/en/Framework";
        public const string SharedFontAssetIdValue =
            "localization:Tables/Shared/Fonts/NotoSansSC-Regular";

        private static readonly string[] shippedLocaleCodes =
        {
            DefaultLocaleCode,
            EnglishLocaleCode,
            AccentedPseudoLocaleCode,
            RightToLeftPseudoLocaleCode,
        };

        public static IReadOnlyList<string> ShippedLocaleCodes => shippedLocaleCodes;

        public static LocalizationTableCatalog Create()
        {
            var englishTable = new AssetId(EnglishTableAssetIdValue);
            return new LocalizationTableCatalog(new[]
            {
                new LocalizationTableRoute(
                    DefaultLocaleCode,
                    DefaultLocaleCode,
                    new AssetId(ChineseTableAssetIdValue)),
                new LocalizationTableRoute(
                    EnglishLocaleCode,
                    EnglishLocaleCode,
                    englishTable),
                new LocalizationTableRoute(
                    AccentedPseudoLocaleCode,
                    EnglishLocaleCode,
                    englishTable,
                    PseudoLocalizationMode.AccentedExpanded),
                new LocalizationTableRoute(
                    RightToLeftPseudoLocaleCode,
                    EnglishLocaleCode,
                    englishTable,
                    PseudoLocalizationMode.RightToLeft),
            });
        }
    }
}

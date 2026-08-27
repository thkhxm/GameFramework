using System;
using System.Collections.Generic;
using TGF.Game.Contracts;

namespace TGF.Game.Generated.Resources
{
    // 此文件由 Stage3ResourceIdGenerator 自动生成，禁止手工修改。
    public static class GameAssetIds
    {
        public static class Bootstrap
        {
            public static readonly AssetId Build_BuildManifest = new AssetId("bootstrap:Build/BuildManifest");
            public static readonly AssetId Fonts_NotoSansSC_Regular = new AssetId("bootstrap:Fonts/NotoSansSC-Regular");
            public static readonly AssetId Fonts_NotoSansSC_Regular_SDF = new AssetId("bootstrap:Fonts/NotoSansSC-Regular SDF");
        }

        public static class Code
        {
            public static readonly AssetId Manifest_Code_Package = new AssetId("code:manifest/code-package");
        }

        public static class Config
        {
            public static readonly AssetId ConfigPackageManifest = new AssetId("config:ConfigPackageManifest");
            public static readonly AssetId Data_Game_Tbconfigpackagemetadata = new AssetId("config:Data/game_tbconfigpackagemetadata");
            public static readonly AssetId Data_Game_Tbitemconfig = new AssetId("config:Data/game_tbitemconfig");
            public static readonly AssetId Data_Game_Tbstarterloadout = new AssetId("config:Data/game_tbstarterloadout");
        }

        public static class Localization
        {
            public static readonly AssetId Tables_Shared_Fonts_NotoSansSC_Regular = new AssetId("localization:Tables/Shared/Fonts/NotoSansSC-Regular");
            public static readonly AssetId Tables_Shared_Fonts_NotoSansSC_Regular_SDF = new AssetId("localization:Tables/Shared/Fonts/NotoSansSC-Regular SDF");
            public static readonly AssetId Tables_Shared_Fonts_NotoSansSC_Regular_Source = new AssetId("localization:Tables/Shared/Fonts/NotoSansSC-Regular.source");
            public static readonly AssetId Tables_Shared_Fonts_OFL_1_1 = new AssetId("localization:Tables/Shared/Fonts/OFL-1.1");
            public static readonly AssetId Tables_Shared_Framework_Shared_Data = new AssetId("localization:Tables/Shared/Framework Shared Data");
            public static readonly AssetId Tables_En_Framework = new AssetId("localization:Tables/en/Framework");
            public static readonly AssetId Tables_Zh_CN_Framework = new AssetId("localization:Tables/zh-CN/Framework");
        }

        public static class Content
        {
            public static readonly AssetId Audio_FrameworkAudioMixer = new AssetId("content:Audio/FrameworkAudioMixer");
        }

        private static readonly IReadOnlyList<AssetId> all =
            Array.AsReadOnly(new AssetId[]
            {
                Bootstrap.Build_BuildManifest,
                Bootstrap.Fonts_NotoSansSC_Regular,
                Bootstrap.Fonts_NotoSansSC_Regular_SDF,
                Code.Manifest_Code_Package,
                Config.ConfigPackageManifest,
                Config.Data_Game_Tbconfigpackagemetadata,
                Config.Data_Game_Tbitemconfig,
                Config.Data_Game_Tbstarterloadout,
                Localization.Tables_Shared_Fonts_NotoSansSC_Regular,
                Localization.Tables_Shared_Fonts_NotoSansSC_Regular_SDF,
                Localization.Tables_Shared_Fonts_NotoSansSC_Regular_Source,
                Localization.Tables_Shared_Fonts_OFL_1_1,
                Localization.Tables_Shared_Framework_Shared_Data,
                Localization.Tables_En_Framework,
                Localization.Tables_Zh_CN_Framework,
                Content.Audio_FrameworkAudioMixer,
            });

        public static IReadOnlyList<AssetId> All => all;
    }

    public static class GameSceneIds
    {
        public static class Content
        {
            public static readonly SceneId Scenes_Stage3LeaseTest = new SceneId("content:Scenes/Stage3LeaseTest");
        }

        private static readonly IReadOnlyList<SceneId> all =
            Array.AsReadOnly(new SceneId[]
            {
                Content.Scenes_Stage3LeaseTest,
            });

        public static IReadOnlyList<SceneId> All => all;
    }
}

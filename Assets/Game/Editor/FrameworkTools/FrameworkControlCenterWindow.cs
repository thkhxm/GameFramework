using System;
using System.Linq;
using TGF.Game.Editor.Build;
using TGF.Game.Editor.Stage0;
using TGF.Game.Editor.Stage3;
using TGF.Game.Editor.Stage4;
using TGF.Game.Editor.Stage5;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace TGF.Game.Editor.FrameworkTools
{
    /// <summary>
    /// 面向框架使用者的正式操作控制台；测试与证据入口保持在独立分区。
    /// </summary>
    public sealed class FrameworkControlCenterWindow : EditorWindow
    {
        public const string WindowTitle = "TGF Framework";

        public static void Open()
        {
            var window = GetWindow<FrameworkControlCenterWindow>();
            window.titleContent = new GUIContent(WindowTitle);
            window.minSize = new Vector2(620f, 680f);
            window.Show();
        }

        public void CreateGUI()
        {
            rootVisualElement.Clear();
            rootVisualElement.style.paddingLeft = 12f;
            rootVisualElement.style.paddingRight = 12f;
            rootVisualElement.style.paddingTop = 10f;
            rootVisualElement.style.paddingBottom = 10f;

            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.Add(CreateTitle());
            scroll.Add(CreateProjectInitializationSection());
            scroll.Add(CreateGenerationSection());
            scroll.Add(CreateResourceBuildSection());
            scroll.Add(CreatePlayerBuildSection());
            scroll.Add(CreateDiagnosticsSection());
            scroll.Add(CreateExamplesSection());
            rootVisualElement.Add(scroll);
        }

        private static VisualElement CreateTitle()
        {
            var container = new VisualElement();
            var title = new Label("TGF Framework 正式操作控制台");
            title.style.fontSize = 20f;
            title.style.unityFontStyleAndWeight = FontStyle.Bold;
            title.style.marginBottom = 4f;
            container.Add(title);
            container.Add(new Label(
                "正式操作复用项目已有生成器与构建门禁；授权资产、签名和发布环境缺失时会明确阻止执行。"));
            return container;
        }

        private static VisualElement CreateProjectInitializationSection()
        {
            var section = CreateSection("项目初始化");
            AddButton(section, "安装或修复 MessagePack", FrameworkMenuCommands.InstallMessagePack);
            AddButton(section, "安装或修复 HybridCLR", FrameworkMenuCommands.InstallHybridClr);
            AddButton(section, "DOTween Pro：自动供给并验证", FrameworkMenuCommands.ProvisionDotween);
            AddButton(
                section,
                "DOTween Pro：选择配置包并自动供给",
                FrameworkMenuCommands.ChooseAndProvisionDotween);
            AddButton(section, "DOTween Pro：捕获已 Setup 配置包", FrameworkMenuCommands.CaptureDotween);
            AddButton(section, "生成项目骨架与基础场景", FrameworkMenuCommands.GenerateProjectSkeleton);
            AddButton(section, "生成 Build Profiles", FrameworkMenuCommands.GenerateBuildProfiles);
            return section;
        }

        private static VisualElement CreateGenerationSection()
        {
            var section = CreateSection("代码与数据生成");
            AddButton(section, "生成强类型资源 ID", FrameworkMenuCommands.GenerateResourceIds);
            AddButton(section, "生成本地化语言表", FrameworkMenuCommands.GenerateLocalization);
            AddButton(section, "生成 Luban 代码与数据", FrameworkMenuCommands.GenerateLuban);
            AddButton(section, "生成并同步 TGF 网络协议", FrameworkMenuCommands.SyncTgfProtocol);
            AddButton(section, "生成表现层资产", FrameworkMenuCommands.GeneratePresentationAssets);
            AddButton(section, "生成 YooAsset 六包设置", FrameworkMenuCommands.GenerateYooAssetSettings);
            return section;
        }

        private static VisualElement CreateResourceBuildSection()
        {
            var section = CreateSection("资源构建");
            var targets = Stage3BuildTargetCatalog.OrderedNames.ToList();
            var target = new PopupField<string>("目标平台", targets, 0);
            var version = new TextField("资源版本") { value = "local-dev" };
            var includeSymbols = new Toggle("SBP 包含开发符号");
            section.Add(target);
            section.Add(version);
            section.Add(includeSymbols);
            AddButton(section, "构建六包 EditorSimulate", () =>
                FrameworkFormalOperations.RunInteractive(
                    "构建六包 EditorSimulate",
                    () => FrameworkFormalOperations.BuildYooAsset(
                        target.value,
                        version.value,
                        false,
                        false)));
            AddButton(section, "构建六包 SBP", () =>
                FrameworkFormalOperations.RunInteractive(
                    "构建六包 SBP",
                    () => FrameworkFormalOperations.BuildYooAsset(
                        target.value,
                        version.value,
                        true,
                        includeSymbols.value)));
            return section;
        }

        private static VisualElement CreatePlayerBuildSection()
        {
            var section = CreateSection("应用构建");
            var profiles = FrameworkBuildProfileCatalog.Definitions
                .Select(definition => definition.ProfileId)
                .ToList();
            var profile = new PopupField<string>("Build Profile", profiles, 0);
            var version = new TextField("统一包版本") { value = "local-dev" };
            section.Add(profile);
            section.Add(version);
            AddButton(section, "执行正式 Player 构建", () =>
                FrameworkFormalOperations.RunInteractive(
                    "正式 Player 构建",
                    () => FrameworkFormalOperations.BuildPlayer(profile.value, version.value)));

            var target = new PopupField<string>(
                "HybridCLR 目标平台",
                Stage3BuildTargetCatalog.OrderedNames.ToList(),
                0);
            section.Add(target);
            AddButton(section, "执行 HybridCLR Generate All", () =>
                FrameworkFormalOperations.RunInteractive(
                    "HybridCLR Generate All/" + target.value,
                    () => FrameworkFormalOperations.GenerateAll(target.value)));
            return section;
        }

        private static VisualElement CreateDiagnosticsSection()
        {
            var section = CreateSection("验证与诊断");
            AddButton(section, "运行框架完整预检", FrameworkMenuCommands.RunFullPreflight);
            AddButton(section, "架构依赖扫描", FrameworkMenuCommands.ValidateArchitecture);
            AddButton(section, "验证 MessagePack", FrameworkMenuCommands.ValidateMessagePack);
            AddButton(section, "验证 DOTween AOT", FrameworkMenuCommands.ValidateDotween);
            AddButton(section, "验证 HybridCLR", FrameworkMenuCommands.ValidateHybridClr);
            AddButton(section, "验证表现层", FrameworkMenuCommands.ValidatePresentation);
            AddButton(section, "验证存档与本地化", FrameworkMenuCommands.ValidateSaveAndLocalization);
            AddButton(section, "验证性能层", FrameworkMenuCommands.ValidatePerformance);
            return section;
        }

        private static VisualElement CreateExamplesSection()
        {
            var section = CreateSection("示例与性能");
            AddButton(section, "构建代码热更演示", FrameworkMenuCommands.BuildHotUpdateDemo);
            AddButton(section, "运行一万对象基准", FrameworkMenuCommands.RunBenchmark);
            AddButton(section, "导入 Player 性能证据", FrameworkMenuCommands.ImportPlayerEvidence);
            return section;
        }

        private static VisualElement CreateSection(string title)
        {
            var section = new VisualElement();
            section.name = "section-" + title;
            section.style.marginTop = 14f;
            section.style.paddingTop = 8f;
            section.style.paddingBottom = 8f;
            section.style.paddingLeft = 8f;
            section.style.paddingRight = 8f;
            section.style.borderTopWidth = 1f;
            section.style.borderBottomWidth = 1f;
            section.style.borderLeftWidth = 1f;
            section.style.borderRightWidth = 1f;
            section.Add(new Label(title)
            {
                style =
                {
                    fontSize = 15f,
                    unityFontStyleAndWeight = FontStyle.Bold,
                    marginBottom = 6f,
                },
            });
            return section;
        }

        private static void AddButton(VisualElement parent, string text, Action action)
        {
            var button = new Button(action) { text = text };
            button.style.height = 26f;
            button.style.marginTop = 2f;
            button.style.marginBottom = 2f;
            parent.Add(button);
        }
    }
}

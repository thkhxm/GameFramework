using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;
using TGF.Game.Audio;
using TGF.Game.Editor.Stage3;
using TGF.Game.Presentation.Effects;
using TGF.Game.Presentation.Input;
using TGF.Game.Presentation.Runtime;
using TGF.Game.Presentation.UI;
using TGF.Game.Resource;
using UnityEditor;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.InputSystem;

namespace TGF.Game.Editor.Stage4
{
    public static class Stage4StaticValidator
    {
        private const string ManifestPath =
            "Assets/Game/Content/ConfigPackage/ConfigPackageManifest.json";
        private const string ConfigDataPath = "Assets/Game/Content/ConfigPackage/Data";
        private const string Stage4PresentationRoot = "Assets/Game/Content/UI/Stage4";
        private const string PresentationLinkXmlPath = "Assets/Game/AOT/Presentation/link.xml";

        [MenuItem("TGF/阶段4/验证表现层静态门禁")]
        public static void Validate()
        {
            ValidateOrThrow();
            Debug.Log("[FRAMEWORK_STAGE4_STATIC_READY] 阶段4静态门禁通过。");
        }

        public static void ValidateForCli()
        {
            Validate();
        }

        public static void ValidateOrThrow()
        {
            ValidatePackages();
            ValidateInputAsset();
            ValidateAudioMixer();
            ValidateUiAssets();
            ValidatePlayerLinkerPreservationOrThrow();
            ValidateContentPackagePrefabDependenciesOrThrow();
            ValidateConfigPackage();
            ValidateGeneratedHeaders();
            ValidateHotUpdateDeviceBoundary();
            ValidateTweenBackend();
        }

        internal static void ValidateTweenBackend()
        {
            using (IPresentationTweenService service = PresentationTweenServiceFactory.Create())
            {
                bool isBuiltIn = service is BuiltInPresentationTweenService;
                if (CommercialTweenAdapterGate.IsAvailable)
                {
                    if (isBuiltIn
                        || !PresentationTweenServiceFactory.TryGetLicensedProvider(
                            out string providerId,
                            out string coreVersion,
                            out string proVersion)
                        || !string.Equals(
                            providerId,
                            "demigiant.dotween.aot",
                            StringComparison.Ordinal)
                        || !string.Equals(
                            coreVersion,
                            CommercialTweenAdapterGate.RequiredCoreVersion,
                            StringComparison.Ordinal)
                        || !string.Equals(
                            proVersion,
                            CommercialTweenAdapterGate.RequiredProVersion,
                            StringComparison.Ordinal))
                    {
                        throw new InvalidOperationException(
                            "DOTween 商业门禁已开启，但 AOT 供应者、版本或工厂选择不一致。");
                    }
                }
                else if (!isBuiltIn)
                {
                    throw new InvalidOperationException(
                        "DOTween 商业门禁关闭时必须继续选择内置 Tween 实现。");
                }
            }
        }

        /// <summary>
        /// ContentPackage 预制体中的 TMP 具体组件不会进入 Player 场景扫描，必须显式阻止 UnityLinker 裁剪。
        /// </summary>
        internal static void ValidatePlayerLinkerPreservationOrThrow()
        {
            string absolutePath = AbsoluteProjectPath(PresentationLinkXmlPath);
            if (!File.Exists(absolutePath))
            {
                throw new FileNotFoundException(
                    "阶段4缺少 AssetBundle 表现类型的 Player 裁剪保留声明。",
                    absolutePath);
            }

            var document = new XmlDocument();
            document.Load(absolutePath);
            XmlElement assembly = document.SelectSingleNode(
                    "/linker/assembly[@fullname='Unity.TextMeshPro']")
                as XmlElement;
            if (assembly == null
                || !string.Equals(
                    assembly.GetAttribute("preserve"),
                    "all",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "阶段4 link.xml 必须完整保留 Unity.TextMeshPro，防止 ContentPackage 预制体脚本在 Player 中丢失。");
            }
        }

        private static void ValidatePackages()
        {
            RequirePackage("Packages/com.unity.inputsystem", "1.20.0");
            RequirePackage("Packages/com.unity.cinemachine", "3.1.7");
            RequirePackage("Packages/com.unity.2d.animation", "15.1.0");
            RequirePackage("Packages/com.unity.ugui", "2.5.0");
            RequirePackage("Packages/com.code-philosophy.luban", "1.2.0");
        }

        private static void RequirePackage(string assetPath, string expectedVersion)
        {
            UnityEditor.PackageManager.PackageInfo package =
                UnityEditor.PackageManager.PackageInfo.FindForAssetPath(assetPath);
            if (package == null)
            {
                throw new InvalidOperationException($"阶段4缺少包：{assetPath}。");
            }

            if (!string.Equals(package.version, expectedVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"包 {package.name} 版本应为 {expectedVersion}，实际为 {package.version}。");
            }
        }

        private static void ValidateInputAsset()
        {
            InputActionAsset asset = AssetDatabase.LoadAssetAtPath<InputActionAsset>(
                Stage4AssetGenerator.InputAssetPath);
            if (asset == null)
            {
                throw new InvalidOperationException("阶段4 InputActionAsset 未导入。");
            }

            RequireActions(asset, InputCommandRouter.GameplayMapName, "Move", "Aim", "UseSkill1", "UseSkill2");
            RequireActions(asset, InputCommandRouter.UiMapName, "Navigate", "Submit", "Cancel", "Point", "Click", "ScrollWheel");
            RequireActions(asset, InputCommandRouter.MenuMapName, "OpenMenu");
            RequireActions(asset, InputCommandRouter.DebugMapName, "ToggleConsole", "ReloadPresentation", "StepFrame");
            RequireBinding(asset, "Gameplay/UseSkill1", "<Keyboard>/1");
            RequireBinding(asset, "Gameplay/UseSkill2", "<Keyboard>/2");
        }

        private static void RequireActions(InputActionAsset asset, string mapName, params string[] actionNames)
        {
            InputActionMap map = asset.FindActionMap(mapName, false)
                ?? throw new InvalidOperationException($"输入资产缺少 Action Map：{mapName}。");
            foreach (string actionName in actionNames)
            {
                if (map.FindAction(actionName, false) == null)
                {
                    throw new InvalidOperationException(
                        $"Action Map {mapName} 缺少 Action：{actionName}。");
                }
            }
        }

        private static void RequireBinding(
            InputActionAsset asset,
            string actionPath,
            string expectedControlPath)
        {
            InputAction action = asset.FindAction(actionPath, false)
                ?? throw new InvalidOperationException($"输入资产缺少 Action：{actionPath}。");
            bool found = action.bindings.Any(binding =>
                string.Equals(binding.path, expectedControlPath, StringComparison.Ordinal));
            if (!found)
            {
                throw new InvalidOperationException(
                    $"Action {actionPath} 缺少绑定：{expectedControlPath}。");
            }
        }

        private static void ValidateUiAssets()
        {
            Stage4PresentationSettings settings =
                AssetDatabase.LoadAssetAtPath<Stage4PresentationSettings>(Stage4AssetGenerator.SettingsPath);
            if (settings == null)
            {
                throw new InvalidOperationException("阶段4表现层设置资产不存在。");
            }

            settings.ValidateOrThrow();
            UiPanelRegistration demoRegistration = settings.Panels
                .Select(entry => entry.CreateRegistration())
                .SingleOrDefault(entry => string.Equals(
                    entry.Id.Value,
                    "ui.stage4.demo",
                    StringComparison.Ordinal));
            if (demoRegistration == null
                || !string.Equals(
                    demoRegistration.PrefabAssetId.Value,
                    Stage4AssetGenerator.DemoPanelContentAddress,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "阶段4演示 Panel 必须使用 ContentPackage 内的稳定资源地址。");
            }

            UiRoot root = AssetDatabase.LoadAssetAtPath<UiRoot>(Stage4AssetGenerator.UiRootPrefabPath);
            if (root == null)
            {
                throw new InvalidOperationException("阶段4 UiRoot Prefab 不存在。");
            }

            foreach (UiLayer layer in Enum.GetValues(typeof(UiLayer)))
            {
                Transform child = root.transform.Find(layer.ToString());
                if (child == null || child.GetComponent<Canvas>() == null)
                {
                    throw new InvalidOperationException($"UiRoot 缺少 Canvas 层：{layer}。");
                }
            }

            GameObject demo = AssetDatabase.LoadAssetAtPath<GameObject>(Stage4AssetGenerator.DemoPanelPrefabPath);
            bool hasPanel = demo != null
                && demo.GetComponents<MonoBehaviour>().Any(component => component is IUiPanel);
            if (demo == null
                || GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(demo) != 0
                || !hasPanel
                || demo.GetComponent<ReusableListView>() == null)
            {
                throw new InvalidOperationException(
                    "阶段4演示 Panel 包含缺失脚本，或缺少 IUiPanel/复用列表组件。");
            }
        }

        /// <summary>
        /// 检测 ContentPackage 收集范围内的预制体是否直接序列化引用了其他独立包资源。
        /// </summary>
        internal static void ValidateContentPackagePrefabDependenciesOrThrow()
        {
            string[] contentRoots =
            {
                ResourcePackageCatalog.GetContentDirectory(ResourcePackageId.Content),
                Stage4PresentationRoot,
            };
            string[] foreignPackageRoots = ResourcePackageCatalog.OrderedIds
                .Where(id => id != ResourcePackageId.Content)
                .Select(ResourcePackageCatalog.GetContentDirectory)
                .Select(NormalizeAssetPath)
                .ToArray();

            string[] prefabPaths = contentRoots
                .Where(AssetDatabase.IsValidFolder)
                .SelectMany(root => AssetDatabase.FindAssets("t:Prefab", new[] { root }))
                .Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => !string.IsNullOrWhiteSpace(path))
                .Select(NormalizeAssetPath)
                .Distinct(StringComparer.Ordinal)
                .OrderBy(path => path, StringComparer.Ordinal)
                .ToArray();
            foreach (string prefabPath in prefabPaths)
            {
                string[] dependencies = AssetDatabase.GetDependencies(prefabPath, false)
                    .Select(NormalizeAssetPath)
                    .Where(path => !string.Equals(path, prefabPath, StringComparison.Ordinal))
                    .OrderBy(path => path, StringComparer.Ordinal)
                    .ToArray();
                foreach (string dependency in dependencies)
                {
                    string ownerRoot = foreignPackageRoots.FirstOrDefault(root =>
                        dependency.StartsWith(root + "/", StringComparison.Ordinal));
                    if (ownerRoot == null)
                    {
                        continue;
                    }

                    throw new InvalidOperationException(
                        $"ContentPackage 预制体禁止直接引用其他独立包资源："
                        + $"{prefabPath} -> {dependency}（包根 {ownerRoot}）。");
                }
            }
        }

        private static string NormalizeAssetPath(string path)
        {
            return (path ?? string.Empty).Replace('\\', '/').TrimEnd('/');
        }

        private static void ValidateAudioMixer()
        {
            AudioMixer mixer = AssetDatabase.LoadAssetAtPath<AudioMixer>(
                Stage4AssetGenerator.AudioMixerPath);
            if (mixer == null)
            {
                throw new InvalidOperationException(
                    $"阶段4 AudioMixer 不存在：{Stage4AssetGenerator.AudioMixerPath}。");
            }

            Stage4AudioMixerAssetUtility.ValidateOrThrow(mixer);
            Stage3ResourceIdGenerator.ValidateGeneratedSource();
            string expectedAddress = FrameworkAudioMixerContract.MixerAssetAddress;
            string generatedSource = File.ReadAllText(
                AbsoluteProjectPath(Stage3ResourceIdGenerator.OutputFilePath),
                Encoding.UTF8);
            if (!generatedSource.Contains(
                    $"new AssetId(\"{expectedAddress}\")",
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    $"阶段4 AudioMixer 未进入强类型资源 ID：{expectedAddress}。");
            }
        }

        private static void ValidateConfigPackage()
        {
            string manifestAbsolute = AbsoluteProjectPath(ManifestPath);
            if (!File.Exists(manifestAbsolute))
            {
                throw new FileNotFoundException("ConfigPackage 清单不存在。", manifestAbsolute);
            }

            ConfigPackageManifest manifest =
                JsonUtility.FromJson<ConfigPackageManifest>(File.ReadAllText(manifestAbsolute, Encoding.UTF8));
            if (manifest == null
                || manifest.generator == null
                || !string.Equals(manifest.generator.version, "4.11.0", StringComparison.Ordinal)
                || manifest.files == null
                || manifest.files.Length != 3)
            {
                throw new InvalidOperationException("ConfigPackage 清单结构或 Luban 版本不符合阶段4基线。");
            }

            var records = new List<ConfigFileRecord>();
            foreach (ConfigFileRecord record in manifest.files.OrderBy(item => item.path, StringComparer.Ordinal))
            {
                if (record == null || string.IsNullOrWhiteSpace(record.path))
                {
                    throw new InvalidOperationException("ConfigPackage 清单包含无效文件记录。");
                }

                string dataPath = AbsoluteProjectPath(ConfigDataPath + "/" + record.path);
                if (!File.Exists(dataPath))
                {
                    throw new FileNotFoundException($"ConfigPackage 数据缺失：{record.path}。", dataPath);
                }

                var file = new FileInfo(dataPath);
                string sha = ComputeFileSha256(dataPath);
                if (file.Length != record.size
                    || !string.Equals(sha, record.sha256, StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidOperationException($"ConfigPackage 数据哈希不匹配：{record.path}。");
                }

                records.Add(record);
            }

            string contentHash = ComputeContentHash(records);
            if (!string.Equals(contentHash, manifest.contentHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("ConfigPackage 总内容哈希不匹配。");
            }
        }

        private static void ValidateGeneratedHeaders()
        {
            string generatedRoot = AbsoluteProjectPath(
                "Assets/Game/HotUpdate/ConfigGenerated/Generated");
            string[] files = Directory.GetFiles(generatedRoot, "*.cs", SearchOption.AllDirectories);
            if (files.Length != 8)
            {
                throw new InvalidOperationException($"Luban 生成代码应为 8 个文件，实际为 {files.Length} 个。");
            }

            foreach (string file in files)
            {
                string text = File.ReadAllText(file, Encoding.UTF8);
                if (!text.Contains("本文件由 Luban 工具自动生成。"))
                {
                    throw new InvalidOperationException($"Luban 生成头未经过确定性中文化：{file}。");
                }
            }
        }

        private static void ValidateHotUpdateDeviceBoundary()
        {
            string hotUpdateRoot = AbsoluteProjectPath("Assets/Game/HotUpdate");
            string[] forbidden =
            {
                "UnityEngine.InputSystem",
                "Unity.Cinemachine",
                "DG.Tweening",
                "Keyboard.current",
                "Gamepad.current",
                "Touchscreen.current",
                "UnityEngine.Input.",
            };

            foreach (string file in Directory.GetFiles(hotUpdateRoot, "*.cs", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file, Encoding.UTF8);
                foreach (string token in forbidden)
                {
                    if (text.Contains(token))
                    {
                        throw new InvalidOperationException(
                            $"HotUpdate 源码越过表现边界：{file} 包含 {token}。");
                    }
                }
            }
        }

        private static string ComputeContentHash(IReadOnlyList<ConfigFileRecord> records)
        {
            var builder = new StringBuilder();
            foreach (ConfigFileRecord record in records)
            {
                builder.Append(record.path)
                    .Append('\0')
                    .Append(record.size)
                    .Append('\0')
                    .Append(record.sha256.ToLowerInvariant())
                    .Append('\n');
            }

            using (SHA256 sha = SHA256.Create())
            {
                return ToLowerHex(sha.ComputeHash(new UTF8Encoding(false).GetBytes(builder.ToString())));
            }
        }

        private static string ComputeFileSha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                return ToLowerHex(sha.ComputeHash(stream));
            }
        }

        private static string ToLowerHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes)
            {
                builder.Append(value.ToString("x2"));
            }

            return builder.ToString();
        }

        private static string AbsoluteProjectPath(string projectRelative)
        {
            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            return Path.GetFullPath(Path.Combine(projectRoot, projectRelative));
        }

        [Serializable]
        private sealed class ConfigPackageManifest
        {
            public string schemaVersion;
            public string dataVersion;
            public string minimumClientVersion;
            public GeneratorRecord generator;
            public ConfigFileRecord[] files;
            public string contentHash;
        }

        [Serializable]
        private sealed class GeneratorRecord
        {
            public string name;
            public string version;
            public string commit;
            public string archiveSha256;
        }

        [Serializable]
        private sealed class ConfigFileRecord
        {
            public string path;
            public long size;
            public string sha256;
        }
    }
}

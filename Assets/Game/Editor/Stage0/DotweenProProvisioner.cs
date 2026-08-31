using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TGF.Game.Presentation.Effects;
using UnityEditor;
using UnityEngine;

namespace TGF.Game.Editor.Stage0
{
    /// <summary>
    /// 只处理已由官方 Utility Panel 完成 Setup 的本机 DOTween Pro 配置包。
    /// </summary>
    public static class DotweenProProvisioner
    {
        public const string CoreVersion = "1.3.030";
        public const string ProVersion = "1.0.430";
        public const string ActivationReadyMarker = "[FRAMEWORK_DOTWEEN_AOT_ACTIVATION_READY]";
        public const string ValidationReadyMarker = "[FRAMEWORK_DOTWEEN_AOT_VALIDATED]";
        public const string CaptureReadyMarker = "[FRAMEWORK_DOTWEEN_CONFIGURED_PACKAGE_READY]";

        private const string VendorRoot = "Assets/Plugins/Demigiant";
        private const string CoreDllPath = VendorRoot + "/DOTween/DOTween.dll";
        private const string ProDllPath = VendorRoot + "/DOTweenPro/DOTweenPro.dll";
        private const string EditorDllPath = VendorRoot + "/DOTween/Editor/DOTweenEditor.dll";
        private const string SettingsPath = "Assets/Resources/DOTweenSettings.asset";
        private const string TemplatePath =
            "Tools/DOTween/Adapter/DotweenPresentationTweenService.Generated.cs.txt";
        private const string LocalRoot = "Assets/TGFLocalLicensed/DOTween";
        private const string GeneratedSourcePath =
            LocalRoot + "/DotweenPresentationTweenService.Generated.cs";
        private const string AssemblyReferencePath =
            LocalRoot + "/TGF.Game.Presentation.AOT.asmref";
        private const string ActivationReceiptPath = LocalRoot + "/activation.json";
        private const string CompilerResponsePath = "Assets/csc.rsp";
        private const string CompilerResponseText = "-define:TGF_DOTWEEN_LICENSED_VALIDATED\n";
        private const string AssemblyReferenceText =
            "{\"reference\":\"GUID:3169e8391f21e2e498845982d5ac505f\"}\n";

        private const long RawPackageLength = 603344;
        private const string RawPackageSha256 =
            "2244448acb4b8cbb2ef97794d1c22d7e4225e1a506fec79c357dafcda6d4882f";
        private const string CoreDllSha256 =
            "5cee7f2b16fd3ba509ecac8bfc95efc9347682956fc4c1efde14618176e34491";
        private const string ProDllSha256 =
            "3e7f6e002364316a3653400cd0779c56894660857e15cb4254594935fe70499e";
        private const string EditorDllSha256 =
            "3ad165ba35862d087dd85c7b15b5d9fd9ec29014574774a38228fc09f415f10b";

        [MenuItem("TGF/Game Framework/阶段 0/捕获已 Setup 的 DOTween Pro 本机包")]
        public static void CaptureConfiguredPackageFromMenu()
        {
            CaptureConfiguredPackage(DefaultConfiguredPackagePath());
        }

        [MenuItem("TGF/Game Framework/阶段 0/验证 DOTween AOT 本机激活")]
        public static void ValidateFromMenu()
        {
            ValidateConfiguredForCli();
        }

        public static void ActivateConfiguredForCli()
        {
            string configuredSha256 = RequireSha256(
                RequireCommandLineValue("-tgfDotweenConfiguredSha256"),
                "DOTween Pro 本机配置包");
            ValidateConfiguredVendorState();

            byte[] templateBytes = File.ReadAllBytes(AbsoluteProjectPath(TemplatePath));
            string templateSha256 = ComputeSha256(templateBytes);
            WriteLocalFile(CompilerResponsePath, new UTF8Encoding(false).GetBytes(CompilerResponseText));
            WriteLocalFile(
                AssemblyReferencePath,
                new UTF8Encoding(false).GetBytes(AssemblyReferenceText));
            WriteLocalFile(GeneratedSourcePath, templateBytes);

            var receipt = new ActivationReceipt
            {
                schemaVersion = "2",
                unityVersion = Application.unityVersion,
                coreVersion = CoreVersion,
                proVersion = ProVersion,
                rawPackageSha256 = RawPackageSha256,
                configuredPackageSha256 = configuredSha256,
                adapterTemplateSha256 = templateSha256,
                settingsSha256 = ComputeFileSha256(AbsoluteProjectPath(SettingsPath)),
            };
            WriteLocalFile(
                ActivationReceiptPath,
                new UTF8Encoding(false).GetBytes(JsonUtility.ToJson(receipt, true) + "\n"));

            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            Debug.Log(
                $"{ActivationReadyMarker} 已生成同程序集 DOTween AOT 实现与本机编译标记。");
        }

        public static void ValidateConfiguredForCli()
        {
            ValidateConfiguredVendorState();
            string expectedConfiguredSha256 = ReadCommandLineValue(
                "-tgfDotweenConfiguredSha256");
            if (expectedConfiguredSha256 != null)
            {
                expectedConfiguredSha256 = RequireSha256(
                    expectedConfiguredSha256,
                    "DOTween Pro 本机配置包");
            }

            RequireExactLocalFile(CompilerResponsePath, new UTF8Encoding(false).GetBytes(CompilerResponseText));
            RequireExactLocalFile(
                AssemblyReferencePath,
                new UTF8Encoding(false).GetBytes(AssemblyReferenceText));
            byte[] templateBytes = File.ReadAllBytes(AbsoluteProjectPath(TemplatePath));
            RequireExactLocalFile(GeneratedSourcePath, templateBytes);

            ActivationReceipt receipt = JsonUtility.FromJson<ActivationReceipt>(
                File.ReadAllText(AbsoluteProjectPath(ActivationReceiptPath), Encoding.UTF8));
            if (receipt == null
                || !string.Equals(receipt.schemaVersion, "2", StringComparison.Ordinal)
                || !string.Equals(receipt.unityVersion, Application.unityVersion, StringComparison.Ordinal)
                || !string.Equals(receipt.coreVersion, CoreVersion, StringComparison.Ordinal)
                || !string.Equals(receipt.proVersion, ProVersion, StringComparison.Ordinal)
                || !string.Equals(receipt.rawPackageSha256, RawPackageSha256, StringComparison.Ordinal)
                || !string.Equals(
                    receipt.adapterTemplateSha256,
                    ComputeSha256(templateBytes),
                    StringComparison.Ordinal)
                || !IsSha256(receipt.configuredPackageSha256)
                || (expectedConfiguredSha256 != null
                    && !string.Equals(
                        receipt.configuredPackageSha256,
                        expectedConfiguredSha256,
                        StringComparison.Ordinal))
                || !string.Equals(
                    receipt.settingsSha256,
                    ComputeFileSha256(AbsoluteProjectPath(SettingsPath)),
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException("DOTween AOT 本机激活回执无效或已漂移。");
            }

            if (!CommercialTweenAdapterGate.IsAvailable
                || !PresentationTweenServiceFactory.TryGetLicensedProvider(
                    out string providerId,
                    out string coreVersion,
                    out string proVersion)
                || !string.Equals(providerId, "demigiant.dotween.aot", StringComparison.Ordinal)
                || !string.Equals(coreVersion, CoreVersion, StringComparison.Ordinal)
                || !string.Equals(proVersion, ProVersion, StringComparison.Ordinal))
            {
                throw new InvalidOperationException("DOTween AOT partial 实现未进入 Presentation 程序集。");
            }

            using (IPresentationTweenService service = PresentationTweenServiceFactory.Create())
            {
                if (!string.Equals(
                        service.GetType().FullName,
                        "TGF.Game.Presentation.Effects.DotweenPresentationTweenService",
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"表现 Tween 工厂未选择 DOTween AOT 实现：{service.GetType().FullName}。");
                }
            }

            Debug.Log(
                $"{ValidationReadyMarker} provider={providerId} core={coreVersion} pro={proVersion}。");
        }

        public static void CaptureConfiguredPackageForCli()
        {
            string output = ReadCommandLineValue("-tgfDotweenConfiguredPackageOutput")
                ?? DefaultConfiguredPackagePath();
            CaptureConfiguredPackage(output);
        }

        public static string DefaultConfiguredPackagePath()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return Path.Combine(
                local,
                "TGF.Game.Framework",
                "LicensedAssets",
                "DOTweenPro",
                ProVersion,
                $"DOTweenPro-{ProVersion}-Unity-{Application.unityVersion}-configured.unitypackage");
        }

        private static void CaptureConfiguredPackage(string outputPath)
        {
            ValidateConfiguredVendorState();
            string resolvedOutput = RequireExternalUnityPackagePath(outputPath);
            Directory.CreateDirectory(Path.GetDirectoryName(resolvedOutput));
            if (File.Exists(resolvedOutput))
            {
                throw new IOException($"DOTween Pro 本机配置包已存在，拒绝覆盖：{resolvedOutput}。");
            }

            string[] exportPaths =
            {
                VendorRoot,
                SettingsPath,
            };
            AssetDatabase.ExportPackage(
                exportPaths,
                resolvedOutput,
                ExportPackageOptions.Recurse);
            var file = new FileInfo(resolvedOutput);
            if (!file.Exists || file.Length <= 0)
            {
                throw new IOException("Unity 未生成 DOTween Pro 本机配置包。");
            }

            var receipt = new ConfiguredPackageReceipt
            {
                schemaVersion = "1",
                unityVersion = Application.unityVersion,
                coreVersion = CoreVersion,
                proVersion = ProVersion,
                sourcePackageLength = RawPackageLength,
                sourcePackageSha256 = RawPackageSha256,
                configuredPackageLength = file.Length,
                configuredPackageSha256 = ComputeFileSha256(resolvedOutput),
                setupMethod = "official-dotween-utility-panel",
            };
            string receiptPath = resolvedOutput + ".receipt.json";
            File.WriteAllText(
                receiptPath,
                JsonUtility.ToJson(receipt, true) + "\n",
                new UTF8Encoding(false));
            Debug.Log(
                $"{CaptureReadyMarker} package={resolvedOutput} receipt={receiptPath} " +
                $"sha256={receipt.configuredPackageSha256}。");
        }

        private static void ValidateConfiguredVendorState()
        {
            RequireFileHash(CoreDllPath, CoreDllSha256);
            RequireFileHash(ProDllPath, ProDllSha256);
            RequireFileHash(EditorDllPath, EditorDllSha256);
            if (!File.Exists(AbsoluteProjectPath(SettingsPath)))
            {
                throw new FileNotFoundException("DOTween 官方 Setup 尚未生成设置资产。", SettingsPath);
            }

            string editorDirectory = AbsoluteProjectPath(VendorRoot + "/DOTween/Editor");
            string[] upgradeFiles = Directory.Exists(editorDirectory)
                ? Directory.GetFiles(editorDirectory, "DOTweenUpgradeManager.*", SearchOption.TopDirectoryOnly)
                : Array.Empty<string>();
            if (upgradeFiles.Length > 0 || IsDotweenSetupRequired())
            {
                throw new InvalidOperationException(
                    "DOTween 官方 Setup 尚未完成；请先在 Utility Panel 执行 Setup DOTween。");
            }
        }

        private static bool IsDotweenSetupRequired()
        {
            Assembly editorAssembly = AppDomain.CurrentDomain.GetAssemblies()
                .SingleOrDefault(value => string.Equals(
                    value.GetName().Name,
                    "DOTweenEditor",
                    StringComparison.Ordinal));
            Type editorUtils = editorAssembly?.GetType("DG.DOTweenEditor.EditorUtils", false, false);
            MethodInfo method = editorUtils?.GetMethod(
                "DOTweenSetupRequired",
                BindingFlags.Public | BindingFlags.Static,
                null,
                Type.EmptyTypes,
                null);
            if (method == null || method.ReturnType != typeof(bool))
            {
                throw new InvalidOperationException(
                    "DOTweenEditor 未提供冻结版本要求的公开 Setup 状态探测器。");
            }

            return (bool)method.Invoke(null, null);
        }

        private static string RequireExternalUnityPackagePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new ArgumentException("DOTween Pro 本机配置包路径不能为空。", nameof(path));
            }

            string resolved = Path.GetFullPath(path);
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (resolved.StartsWith(
                    projectRoot + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetExtension(resolved), ".unitypackage", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "DOTween Pro 本机配置包必须位于项目外且扩展名为 .unitypackage。");
            }

            return resolved;
        }

        private static void RequireFileHash(string assetPath, string expectedSha256)
        {
            string absolute = AbsoluteProjectPath(assetPath);
            if (!File.Exists(absolute)
                || !string.Equals(
                    ComputeFileSha256(absolute),
                    expectedSha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException($"DOTween 本机文件缺失或身份不匹配：{assetPath}。");
            }
        }

        private static void RequireExactLocalFile(string assetPath, byte[] expected)
        {
            string absolute = AbsoluteProjectPath(assetPath);
            if (!File.Exists(absolute) || !File.ReadAllBytes(absolute).SequenceEqual(expected))
            {
                throw new InvalidDataException($"DOTween AOT 本机文件缺失或漂移：{assetPath}。");
            }
        }

        private static void WriteLocalFile(string assetPath, byte[] bytes)
        {
            string absolute = AbsoluteProjectPath(assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(absolute));
            if (File.Exists(absolute) && File.ReadAllBytes(absolute).SequenceEqual(bytes))
            {
                return;
            }

            string temporary = absolute + ".tmp";
            File.WriteAllBytes(temporary, bytes);
            if (File.Exists(absolute))
            {
                File.Delete(absolute);
            }

            File.Move(temporary, absolute);
        }

        private static string RequireCommandLineValue(string key)
        {
            return ReadCommandLineValue(key)
                   ?? throw new ArgumentException($"命令行缺少参数：{key}。");
        }

        private static string ReadCommandLineValue(string key)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (var index = 0; index < arguments.Length - 1; index++)
            {
                if (string.Equals(arguments[index], key, StringComparison.Ordinal))
                {
                    return arguments[index + 1];
                }
            }

            return null;
        }

        private static string RequireSha256(string value, string description)
        {
            if (!IsSha256(value))
            {
                throw new ArgumentException($"{description} SHA-256 无效。", nameof(value));
            }

            return value.ToLowerInvariant();
        }

        private static bool IsSha256(string value)
        {
            return value != null
                   && value.Length == 64
                   && value.All(character => character >= '0' && character <= '9'
                                             || character >= 'a' && character <= 'f'
                                             || character >= 'A' && character <= 'F');
        }

        private static string ComputeFileSha256(string path)
        {
            using (FileStream stream = File.OpenRead(path))
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(stream));
            }
        }

        private static string ComputeSha256(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
            {
                return ToHex(sha.ComputeHash(bytes));
            }
        }

        private static string ToHex(byte[] bytes)
        {
            var builder = new StringBuilder(bytes.Length * 2);
            foreach (byte value in bytes)
            {
                builder.Append(value.ToString("x2"));
            }

            return builder.ToString();
        }

        private static string AbsoluteProjectPath(string projectRelativePath)
        {
            return Path.GetFullPath(Path.Combine(
                Application.dataPath,
                "..",
                projectRelativePath.Replace('/', Path.DirectorySeparatorChar)));
        }

        [Serializable]
        private sealed class ActivationReceipt
        {
            public string schemaVersion;
            public string unityVersion;
            public string coreVersion;
            public string proVersion;
            public string rawPackageSha256;
            public string configuredPackageSha256;
            public string adapterTemplateSha256;
            public string settingsSha256;
        }

        [Serializable]
        private sealed class ConfiguredPackageReceipt
        {
            public string schemaVersion;
            public string unityVersion;
            public string coreVersion;
            public string proVersion;
            public long sourcePackageLength;
            public string sourcePackageSha256;
            public long configuredPackageLength;
            public string configuredPackageSha256;
            public string setupMethod;
        }
    }
}

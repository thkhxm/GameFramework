using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using TGF.Game.Presentation.Effects;
using UnityEditor;
using UnityEngine;
using CompilationPipeline = UnityEditor.Compilation.CompilationPipeline;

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
        public const string ProvisioningReadyMarker = "[FRAMEWORK_DOTWEEN_PROVISIONING_READY]";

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
        private const string PendingConfiguredSha256SessionKey =
            "TGF.Game.Framework.DOTween.PendingConfiguredSha256";

        private const long RawPackageLength = 603344;
        private const string RawPackageSha256 =
            "2244448acb4b8cbb2ef97794d1c22d7e4225e1a506fec79c357dafcda6d4882f";
        private const string CoreDllSha256 =
            "5cee7f2b16fd3ba509ecac8bfc95efc9347682956fc4c1efde14618176e34491";
        private const string ProDllSha256 =
            "3e7f6e002364316a3653400cd0779c56894660857e15cb4254594935fe70499e";
        private const string EditorDllSha256 =
            "3ad165ba35862d087dd85c7b15b5d9fd9ec29014574774a38228fc09f415f10b";

        public static void CaptureConfiguredPackageFromMenu()
        {
            CaptureConfiguredPackage(DefaultConfiguredPackagePath());
        }

        public static void ValidateFromMenu()
        {
            ValidateConfiguredForCli();
        }

        /// <summary>
        /// 使用默认本机配置包完成导入、AOT 激活与重编译后验证。
        /// </summary>
        public static void ProvisionDefaultConfiguredPackageFromMenu()
        {
            ProvisionConfiguredPackage(DefaultConfiguredPackagePath());
        }

        /// <summary>
        /// 让用户选择项目外配置包，然后完成正式供给流程。
        /// </summary>
        public static void ChooseAndProvisionConfiguredPackageFromMenu()
        {
            string selected = EditorUtility.OpenFilePanel(
                "选择已完成官方 Setup 的 DOTween Pro 配置包",
                Path.GetDirectoryName(DefaultConfiguredPackagePath()),
                "unitypackage");
            if (!string.IsNullOrWhiteSpace(selected))
            {
                ProvisionConfiguredPackage(selected);
            }
        }

        public static void ActivateConfiguredForCli()
        {
            string configuredSha256 = RequireSha256(
                RequireCommandLineValue("-tgfDotweenConfiguredSha256"),
                "DOTween Pro 本机配置包");
            ActivateConfigured(configuredSha256);
        }

        private static void ActivateConfigured(string configuredSha256)
        {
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
            string expectedConfiguredSha256 = ReadCommandLineValue(
                "-tgfDotweenConfiguredSha256");
            if (expectedConfiguredSha256 != null)
            {
                expectedConfiguredSha256 = RequireSha256(
                    expectedConfiguredSha256,
                    "DOTween Pro 本机配置包");
            }

            ValidateConfigured(expectedConfiguredSha256);
        }

        /// <summary>
        /// 验证当前本机 DOTween、生成适配器、编译标记与实际工厂选择。
        /// </summary>
        public static void ValidateConfigured(string expectedConfiguredSha256 = null)
        {
            ValidateConfiguredVendorState();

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

        /// <summary>
        /// 在当前 Editor 进程内执行与 PowerShell 正式入口一致的本机供给。
        /// </summary>
        public static void ProvisionConfiguredPackage(string configuredPackagePath)
        {
            string packagePath = RequireExternalUnityPackagePath(configuredPackagePath);
            string configuredSha256 = ValidateConfiguredPackageAndReceipt(packagePath);
            if (TryValidateConfigured(configuredSha256))
            {
                Debug.Log(
                    $"{ProvisioningReadyMarker} DOTween Pro 本机供给已处于有效状态，无需重复导入。");
                return;
            }

            bool corePresent = File.Exists(AbsoluteProjectPath(CoreDllPath));
            bool proPresent = File.Exists(AbsoluteProjectPath(ProDllPath));
            bool vendorPresent = Directory.Exists(AbsoluteProjectPath(VendorRoot));
            bool settingsPresent = File.Exists(AbsoluteProjectPath(SettingsPath));
            if (corePresent != proPresent
                || vendorPresent && !(corePresent && proPresent)
                || settingsPresent && !(corePresent && proPresent))
            {
                throw new InvalidOperationException("现有 DOTween Pro 是不完整或混合安装，拒绝自动覆盖。");
            }

            SessionState.SetString(PendingConfiguredSha256SessionKey, configuredSha256);
            try
            {
                if (!corePresent)
                {
                    ImportConfiguredPackagePreservingProjectSettings(packagePath);
                }

                ValidateConfiguredVendorState();
                ActivateConfigured(configuredSha256);
                CompilationPipeline.RequestScriptCompilation();
            }
            catch (Exception)
            {
                SessionState.EraseString(PendingConfiguredSha256SessionKey);
                throw;
            }

            Debug.Log(
                $"{ActivationReadyMarker} 已请求脚本重编译；编译完成后会自动执行最终验证。");
        }

        [InitializeOnLoadMethod]
        private static void ResumePendingProvisioningAfterReload()
        {
            if (!string.IsNullOrWhiteSpace(
                    SessionState.GetString(PendingConfiguredSha256SessionKey, string.Empty)))
            {
                EditorApplication.delayCall += ValidatePendingProvisioning;
            }
        }

        private static void ValidatePendingProvisioning()
        {
            if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            {
                EditorApplication.delayCall += ValidatePendingProvisioning;
                return;
            }

            string configuredSha256 = SessionState.GetString(
                PendingConfiguredSha256SessionKey,
                string.Empty);
            if (string.IsNullOrWhiteSpace(configuredSha256))
            {
                return;
            }

            try
            {
                ValidateConfigured(configuredSha256);
                SessionState.EraseString(PendingConfiguredSha256SessionKey);
                Debug.Log(
                    $"{ProvisioningReadyMarker} DOTween Pro 已完成导入、AOT 激活与最终验证。");
                if (!Application.isBatchMode)
                {
                    EditorUtility.DisplayDialog(
                        "DOTween Pro 自动供给",
                        "DOTween Pro 已完成导入、AOT 激活与最终验证。",
                        "确定");
                }
            }
            catch (Exception exception)
            {
                SessionState.EraseString(PendingConfiguredSha256SessionKey);
                Debug.LogException(exception);
                if (!Application.isBatchMode)
                {
                    EditorUtility.DisplayDialog(
                        "DOTween Pro 自动供给失败",
                        exception.Message,
                        "确定");
                }
            }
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

        private static bool TryValidateConfigured(string configuredSha256)
        {
            try
            {
                ValidateConfigured(configuredSha256);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static string ValidateConfiguredPackageAndReceipt(string packagePath)
        {
            if (!File.Exists(packagePath))
            {
                throw new FileNotFoundException(
                    "缺少已完成官方 Setup 的 DOTween Pro 本机配置包。",
                    packagePath);
            }

            string receiptPath = packagePath + ".receipt.json";
            if (!File.Exists(receiptPath))
            {
                throw new FileNotFoundException("DOTween Pro 本机配置包缺少回执。", receiptPath);
            }

            var receipt = JsonUtility.FromJson<ConfiguredPackageReceipt>(
                File.ReadAllText(receiptPath, Encoding.UTF8));
            var packageFile = new FileInfo(packagePath);
            string configuredSha256 = ComputeFileSha256(packagePath);
            if (receipt == null
                || !string.Equals(receipt.schemaVersion, "1", StringComparison.Ordinal)
                || !string.Equals(receipt.unityVersion, Application.unityVersion, StringComparison.Ordinal)
                || !string.Equals(receipt.coreVersion, CoreVersion, StringComparison.Ordinal)
                || !string.Equals(receipt.proVersion, ProVersion, StringComparison.Ordinal)
                || receipt.sourcePackageLength != RawPackageLength
                || !string.Equals(receipt.sourcePackageSha256, RawPackageSha256, StringComparison.Ordinal)
                || receipt.configuredPackageLength != packageFile.Length
                || !string.Equals(
                    receipt.configuredPackageSha256,
                    configuredSha256,
                    StringComparison.Ordinal)
                || !string.Equals(
                    receipt.setupMethod,
                    "official-dotween-utility-panel",
                    StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"DOTween Pro 本机配置包回执或字节身份不匹配：{receiptPath}。");
            }

            return configuredSha256;
        }

        private static void ImportConfiguredPackagePreservingProjectSettings(string packagePath)
        {
            string projectSettingsPath = AbsoluteProjectPath("ProjectSettings/ProjectSettings.asset");
            if (!File.Exists(projectSettingsPath))
            {
                throw new FileNotFoundException(
                    "DOTween Pro 自动供给缺少 ProjectSettings.asset。",
                    projectSettingsPath);
            }

            byte[] projectSettingsBytes = File.ReadAllBytes(projectSettingsPath);
            try
            {
                AssetDatabase.ImportPackage(packagePath, false);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
            finally
            {
                if (!File.Exists(projectSettingsPath)
                    || !File.ReadAllBytes(projectSettingsPath).SequenceEqual(projectSettingsBytes))
                {
                    File.WriteAllBytes(projectSettingsPath, projectSettingsBytes);
                }
            }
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

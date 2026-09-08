using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace TGF.Game.Editor.ThirdPartySdk
{
    /// <summary>
    /// 从已验证 lock 生成确定性的 asmdef，并为 provider 装配提供不假设工厂签名的强类型模型。
    /// </summary>
    public static class SdkCompositionGenerator
    {
        private const string FoundationAssembly = "TGF.Game.Foundation.AOT";
        private const string RuntimeAssembly = "TGF.Game.SDK.Runtime.AOT";

        public static SdkCompositionPlan CreateVerifiedPlan(string lockPath)
        {
            var resolvedLockPath = SdkProjectPaths.ResolveLockPath(lockPath);
            var lockModel = SdkMetadataReader.ReadLock(resolvedLockPath);
            var selectionPath = SdkProjectPaths.GetSelectionPath(lockModel.SelectionId);
            var selection = SdkMetadataReader.ReadSelection(selectionPath);
            var catalogPath = SdkProjectPaths.GetProjectPath(SdkProjectPaths.CatalogAssetPath);
            SdkToolingBridge.VerifyLock(
                catalogPath,
                selectionPath,
                resolvedLockPath,
                lockModel.SelectionId,
                lockModel.SdkGraphSha256);
            return CreatePlan(lockModel, selection);
        }

        public static byte[] RenderAssemblyDefinition(SdkCompositionPlan plan)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            var builder = new StringBuilder();
            builder.Append("{\n")
                .Append("  \"name\": \"TGF.Game.SDK.Composition.AOT\",\n")
                .Append("  \"rootNamespace\": \"TGF.Game.SDK.Composition\",\n")
                .Append("  \"references\": [\n");
            for (var index = 0; index < plan.AssemblyReferences.Count; index++)
            {
                builder.Append("    \"")
                    .Append(EscapeJson(plan.AssemblyReferences[index]))
                    .Append('"');
                if (index < plan.AssemblyReferences.Count - 1)
                {
                    builder.Append(',');
                }

                builder.Append('\n');
            }

            builder.Append("  ],\n")
                .Append("  \"includePlatforms\": [],\n")
                .Append("  \"excludePlatforms\": [],\n")
                .Append("  \"allowUnsafeCode\": false,\n")
                .Append("  \"overrideReferences\": false,\n")
                .Append("  \"precompiledReferences\": [],\n")
                .Append("  \"autoReferenced\": false,\n")
                .Append("  \"defineConstraints\": [],\n")
                .Append("  \"versionDefines\": [],\n")
                .Append("  \"noEngineReferences\": false\n")
                .Append("}\n");
            return new UTF8Encoding(false).GetBytes(builder.ToString());
        }

        public static byte[] RenderSdkNoneSource(SdkCompositionPlan plan)
        {
            RequireSdkNonePlan(plan);
            var text =
                "using TGF.Game.Foundation;\n" +
                "using TGF.Game.SDK.Runtime;\n" +
                "\n" +
                "namespace TGF.Game.SDK.Composition\n" +
                "{\n" +
                "    /// <summary>\n" +
                "    /// sdk-none 的可提交生成基线。非默认选择由锁文件确定性重建本文件与 asmdef。\n" +
                "    /// </summary>\n" +
                "    public static class SdkCompositionFactory\n" +
                "    {\n" +
                "        public const string SelectionId = \"sdk-none\";\n" +
                "        public const string GraphSha256 =\n" +
                $"            \"{plan.SdkGraphSha256}\";\n" +
                "\n" +
                "        public static SdkComposition Create()\n" +
                "        {\n" +
                "            var authentication = new DisabledAuthenticationService();\n" +
                "            var advertisements = new DisabledAdvertisementService();\n" +
                "            var analytics = new DisabledAnalyticsService();\n" +
                "            return new SdkComposition(\n" +
                "                authentication,\n" +
                "                advertisements,\n" +
                "                analytics,\n" +
                "                new IFrameworkService[]\n" +
                "                {\n" +
                "                    authentication,\n" +
                "                    advertisements,\n" +
                "                    analytics,\n" +
                "                });\n" +
                "        }\n" +
                "    }\n" +
                "}\n";
            return new UTF8Encoding(false).GetBytes(text);
        }

        public static void WriteAssemblyDefinition(SdkCompositionPlan plan)
        {
            WriteAtomic(
                SdkProjectPaths.GetProjectPath(
                    SdkProjectPaths.CompositionAsmdefAssetPath),
                RenderAssemblyDefinition(plan));
        }

        public static void WriteSdkNoneBaseline(SdkCompositionPlan plan)
        {
            RequireSdkNonePlan(plan);
            WriteAssemblyDefinition(plan);
            WriteAtomic(
                SdkProjectPaths.GetProjectPath(
                    SdkProjectPaths.CompositionSourceAssetPath),
                RenderSdkNoneSource(plan));
        }

        public static void WriteMaterializationReceipt(
            SdkCompositionPlan plan,
            IReadOnlyList<SdkProviderMaterialization> materializations)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            if (!plan.RequiresProviderMaterialization)
            {
                throw new InvalidOperationException(
                    "sdk-none 不得写入 provider Composition 物化收据。");
            }

            if (materializations == null)
            {
                throw new ArgumentNullException(nameof(materializations));
            }

            var asmdefPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.CompositionAsmdefAssetPath);
            var sourcePath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.CompositionSourceAssetPath);
            RequireBytesEqual(
                RenderAssemblyDefinition(plan),
                File.ReadAllBytes(asmdefPath),
                "当前 Composition asmdef 与计划不一致");
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException(
                    "非默认选择缺少已物化的强类型 Composition C#。",
                    sourcePath);
            }

            var bindingMap = new Dictionary<string, SdkProviderMaterialization>(
                StringComparer.Ordinal);
            foreach (var materialization in materializations)
            {
                if (materialization == null
                    || string.IsNullOrWhiteSpace(materialization.NodeId)
                    || !bindingMap.TryAdd(materialization.NodeId, materialization))
                {
                    throw new InvalidDataException(
                        "Composition 物化绑定包含空值或重复 nodeId。");
                }
            }

            if (bindingMap.Count != plan.Providers.Count)
            {
                throw new InvalidDataException(
                    "Composition 物化绑定数量与选择的 provider 数量不一致。");
            }

            var builder = new StringBuilder();
            builder.Append('{')
                .Append("\"assemblyDefinitionSha256\":\"")
                .Append(SdkProjectPaths.ComputeFileSha256(asmdefPath))
                .Append("\",\"generatedSourceSha256\":\"")
                .Append(SdkProjectPaths.ComputeFileSha256(sourcePath))
                .Append("\",\"providers\":[");
            for (var index = 0; index < plan.Providers.Count; index++)
            {
                var provider = plan.Providers[index];
                if (!bindingMap.TryGetValue(provider.NodeId, out var binding))
                {
                    throw new InvalidDataException(
                        $"Composition 物化绑定缺少 provider：{provider.NodeId}。");
                }

                if (!string.Equals(
                        binding.ConfigurationReference,
                        provider.ConfigurationReference,
                        StringComparison.Ordinal))
                {
                    throw new InvalidDataException(
                        $"provider {provider.NodeId} 的配置引用与 selection 不一致。");
                }

                var configurationPath = ResolveConfigurationPath(
                    binding.ConfigurationPath,
                    provider.NodeId);
                var relativeConfigurationPath = GetProjectRelativePath(configurationPath);
                if (index > 0)
                {
                    builder.Append(',');
                }

                builder.Append('{')
                    .Append("\"adapterAssembly\":\"")
                    .Append(EscapeJson(provider.AdapterAssembly))
                    .Append("\",\"configurationPath\":\"")
                    .Append(EscapeJson(relativeConfigurationPath))
                    .Append("\",\"configurationReference\":\"")
                    .Append(EscapeJson(provider.ConfigurationReference))
                    .Append("\",\"configurationSha256\":\"")
                    .Append(SdkProjectPaths.ComputeFileSha256(configurationPath))
                    .Append("\",\"factoryType\":\"")
                    .Append(EscapeJson(provider.FactoryType))
                    .Append("\",\"nodeId\":\"")
                    .Append(EscapeJson(provider.NodeId))
                    .Append("\"}");
            }

            builder.Append("],\"schemaVersion\":1,\"sdkGraphSha256\":\"")
                .Append(plan.SdkGraphSha256)
                .Append("\",\"selectionId\":\"")
                .Append(EscapeJson(plan.SelectionId))
                .Append("\"}\n");
            WriteAtomic(
                SdkProjectPaths.GetProjectPath(
                    SdkProjectPaths.MaterializationReceiptAssetPath),
                new UTF8Encoding(false).GetBytes(builder.ToString()));
        }

        internal static SdkCompositionPlan CreatePlan(
            SdkLockModel lockModel,
            SdkSelectionModel selection)
        {
            if (lockModel == null)
            {
                throw new ArgumentNullException(nameof(lockModel));
            }

            if (selection == null)
            {
                throw new ArgumentNullException(nameof(selection));
            }

            if (!string.Equals(
                    lockModel.SelectionId,
                    selection.SelectionId,
                    StringComparison.Ordinal)
                || !string.Equals(lockModel.Target, selection.Target, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    "SDK lock 与 selection 的身份或目标不一致。");
            }

            var selectedNodes = new HashSet<string>(
                selection.SelectedNodes,
                StringComparer.Ordinal);
            var entries = lockModel.Composition
                .OrderBy(value => value.NodeId, StringComparer.Ordinal)
                .ToArray();
            if (entries.Length != selectedNodes.Count)
            {
                throw new InvalidDataException(
                    "SDK lock Composition 数量与 selection 根数量不一致。");
            }

            var providers = new SdkCompositionProvider[entries.Length];
            var references = new HashSet<string>(StringComparer.Ordinal)
            {
                FoundationAssembly,
                RuntimeAssembly,
            };
            for (var index = 0; index < entries.Length; index++)
            {
                var entry = entries[index];
                if (!selectedNodes.Contains(entry.NodeId)
                    || !selection.ConfigurationReferences.TryGetValue(
                        entry.NodeId,
                        out var configurationReference))
                {
                    throw new InvalidDataException(
                        $"Composition 条目未被 selection 完整绑定：{entry.NodeId}。");
                }

                ValidateClrTypeName(entry.FactoryType, "factoryType");
                ValidateAssemblyName(entry.AdapterAssembly, "adapterAssembly");
                if (!references.Add(entry.AdapterAssembly))
                {
                    throw new InvalidDataException(
                        $"多个 provider 复用了同一 adapterAssembly：{entry.AdapterAssembly}。");
                }

                providers[index] = new SdkCompositionProvider(
                    entry.NodeId,
                    entry.Capability,
                    entry.ProviderId,
                    entry.AdapterAssembly,
                    entry.FactoryType,
                    configurationReference);
            }

            var sortedReferences = references
                .OrderBy(value => value, StringComparer.Ordinal)
                .ToArray();
            return new SdkCompositionPlan(
                lockModel.SelectionId,
                lockModel.SdkGraphSha256,
                lockModel.Target,
                providers,
                sortedReferences);
        }

        internal static void ValidateCurrentFiles(SdkCompositionPlan plan)
        {
            var asmdefPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.CompositionAsmdefAssetPath);
            if (!File.Exists(asmdefPath))
            {
                throw new FileNotFoundException("Composition asmdef 不存在。", asmdefPath);
            }

            RequireBytesEqual(
                RenderAssemblyDefinition(plan),
                File.ReadAllBytes(asmdefPath),
                "Composition asmdef 未按当前 SDK lock 确定性生成");

            var sourcePath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.CompositionSourceAssetPath);
            if (!File.Exists(sourcePath))
            {
                throw new FileNotFoundException("Composition C# 不存在。", sourcePath);
            }

            var receiptPath = SdkProjectPaths.GetProjectPath(
                SdkProjectPaths.MaterializationReceiptAssetPath);
            if (!plan.RequiresProviderMaterialization)
            {
                RequireBytesEqual(
                    RenderSdkNoneSource(plan),
                    File.ReadAllBytes(sourcePath),
                    "sdk-none Composition C# 不是可提交生成基线");
                if (File.Exists(receiptPath))
                {
                    throw new InvalidDataException(
                        "sdk-none 工作区残留 provider Composition 物化收据。");
                }

                return;
            }

            ValidateMaterializationReceipt(plan, receiptPath, asmdefPath, sourcePath);
        }

        private static void ValidateMaterializationReceipt(
            SdkCompositionPlan plan,
            string receiptPath,
            string asmdefPath,
            string sourcePath)
        {
            if (!File.Exists(receiptPath))
            {
                throw new FileNotFoundException(
                    "非默认 SDK 选择缺少强类型 Composition 物化收据；禁止猜测 provider 工厂签名或配置。",
                    receiptPath);
            }

            var root = SdkStrictJson.ParseFile(receiptPath, true);
            if (root.RequireProperty("schemaVersion", "$receipt")
                    .RequireInt32("$receipt.schemaVersion") != 1)
            {
                throw new InvalidDataException("不支持 Composition 物化收据版本。");
            }

            RequireEqual(
                root.RequireProperty("selectionId", "$receipt")
                    .RequireString("$receipt.selectionId"),
                plan.SelectionId,
                "Composition 收据 selectionId");
            RequireEqual(
                root.RequireProperty("sdkGraphSha256", "$receipt")
                    .RequireString("$receipt.sdkGraphSha256"),
                plan.SdkGraphSha256,
                "Composition 收据 sdkGraphSha256");
            RequireEqual(
                root.RequireProperty("assemblyDefinitionSha256", "$receipt")
                    .RequireString("$receipt.assemblyDefinitionSha256"),
                SdkProjectPaths.ComputeFileSha256(asmdefPath),
                "Composition 收据 asmdef 摘要");
            RequireEqual(
                root.RequireProperty("generatedSourceSha256", "$receipt")
                    .RequireString("$receipt.generatedSourceSha256"),
                SdkProjectPaths.ComputeFileSha256(sourcePath),
                "Composition 收据 C# 摘要");

            var providerValues = root.RequireProperty("providers", "$receipt")
                .RequireArray("$receipt.providers");
            if (providerValues.Count != plan.Providers.Count)
            {
                throw new InvalidDataException(
                    "Composition 收据 provider 数量与计划不一致。");
            }

            for (var index = 0; index < providerValues.Count; index++)
            {
                var path = $"$receipt.providers[{index}]";
                var provider = plan.Providers[index];
                var value = providerValues[index];
                RequireEqual(ReadString(value, "nodeId", path), provider.NodeId, path + ".nodeId");
                RequireEqual(
                    ReadString(value, "adapterAssembly", path),
                    provider.AdapterAssembly,
                    path + ".adapterAssembly");
                RequireEqual(
                    ReadString(value, "factoryType", path),
                    provider.FactoryType,
                    path + ".factoryType");
                RequireEqual(
                    ReadString(value, "configurationReference", path),
                    provider.ConfigurationReference,
                    path + ".configurationReference");
                var configurationPath = ResolveConfigurationPath(
                    ReadString(value, "configurationPath", path),
                    provider.NodeId);
                RequireEqual(
                    ReadString(value, "configurationSha256", path),
                    SdkProjectPaths.ComputeFileSha256(configurationPath),
                    path + ".configurationSha256");
            }
        }

        private static string ResolveConfigurationPath(string path, string nodeId)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                throw new InvalidDataException(
                    $"provider {nodeId} 缺少已物化配置路径。");
            }

            var fullPath = Path.GetFullPath(
                Path.IsPathRooted(path)
                    ? path
                    : Path.Combine(SdkProjectPaths.ProjectRoot, path));
            SdkProjectPaths.RequireWithin(
                fullPath,
                SdkProjectPaths.ProjectRoot,
                $"provider {nodeId} 配置");
            if (!File.Exists(fullPath))
            {
                throw new FileNotFoundException(
                    $"provider {nodeId} 的已物化配置不存在。",
                    fullPath);
            }

            return fullPath;
        }

        private static string GetProjectRelativePath(string path)
        {
            var root = SdkProjectPaths.ProjectRoot.TrimEnd(
                Path.DirectorySeparatorChar,
                Path.AltDirectorySeparatorChar);
            SdkProjectPaths.RequireWithin(path, root, "provider 配置");
            return SdkProjectPaths.NormalizeAssetPath(
                path.Substring(root.Length + 1));
        }

        private static void RequireSdkNonePlan(SdkCompositionPlan plan)
        {
            if (plan == null)
            {
                throw new ArgumentNullException(nameof(plan));
            }

            if (!string.Equals(plan.SelectionId, "sdk-none", StringComparison.Ordinal)
                || plan.Providers.Count != 0
                || !string.Equals(plan.Target, "any", StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "完整 C# 基线只允许从 sdk-none 空 provider 计划生成。");
            }
        }

        private static void ValidateAssemblyName(string value, string field)
        {
            if (string.IsNullOrWhiteSpace(value)
                || value.IndexOfAny(new[] { '"', '\r', '\n', '\0' }) >= 0)
            {
                throw new InvalidDataException($"{field} 不是安全程序集名。");
            }
        }

        private static void ValidateClrTypeName(string value, string field)
        {
            ValidateAssemblyName(value, field);
            var segments = value.Split('.');
            if (segments.Length < 2 || segments.Any(segment => !IsIdentifier(segment)))
            {
                throw new InvalidDataException($"{field} 不是完整 CLR 类型名：{value}。");
            }
        }

        private static bool IsIdentifier(string value)
        {
            if (string.IsNullOrEmpty(value)
                || !(char.IsLetter(value[0]) || value[0] == '_'))
            {
                return false;
            }

            for (var index = 1; index < value.Length; index++)
            {
                if (!(char.IsLetterOrDigit(value[index]) || value[index] == '_'))
                {
                    return false;
                }
            }

            return true;
        }

        private static string EscapeJson(string value)
        {
            var builder = new StringBuilder();
            foreach (var character in value)
            {
                switch (character)
                {
                    case '"': builder.Append("\\\""); break;
                    case '\\': builder.Append("\\\\"); break;
                    case '\b': builder.Append("\\b"); break;
                    case '\f': builder.Append("\\f"); break;
                    case '\n': builder.Append("\\n"); break;
                    case '\r': builder.Append("\\r"); break;
                    case '\t': builder.Append("\\t"); break;
                    default:
                        if (character < 0x20)
                        {
                            builder.Append("\\u")
                                .Append(((int)character).ToString("x4"));
                        }
                        else
                        {
                            builder.Append(character);
                        }

                        break;
                }
            }

            return builder.ToString();
        }

        private static string ReadString(
            SdkJsonValue parent,
            string name,
            string jsonPath)
        {
            return parent.RequireProperty(name, jsonPath)
                .RequireString(jsonPath + "." + name);
        }

        private static void RequireEqual(string actual, string expected, string field)
        {
            if (!string.Equals(actual, expected, StringComparison.Ordinal))
            {
                throw new InvalidDataException(
                    $"{field} 不匹配；期望 {expected}，实际 {actual}。");
            }
        }

        private static void RequireBytesEqual(
            byte[] expected,
            byte[] actual,
            string message)
        {
            if (expected == null || actual == null || expected.Length != actual.Length)
            {
                throw new InvalidDataException(message + "。");
            }

            for (var index = 0; index < expected.Length; index++)
            {
                if (expected[index] != actual[index])
                {
                    throw new InvalidDataException(
                        $"{message}；首个差异偏移为 {index}。");
                }
            }
        }

        private static void WriteAtomic(string path, byte[] bytes)
        {
            var directory = Path.GetDirectoryName(path);
            if (string.IsNullOrWhiteSpace(directory))
            {
                throw new InvalidOperationException("Composition 输出路径缺少目录。");
            }

            Directory.CreateDirectory(directory);
            var temporaryPath = Path.Combine(
                directory,
                "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                File.WriteAllBytes(temporaryPath, bytes);
                if (!string.Equals(
                        SdkProjectPaths.ComputeFileSha256(temporaryPath),
                        SdkProjectPaths.ComputeSha256(bytes),
                        StringComparison.Ordinal))
                {
                    throw new IOException("Composition 临时文件摘要复验失败。");
                }

                if (File.Exists(path))
                {
                    File.Replace(temporaryPath, path, null);
                }
                else
                {
                    File.Move(temporaryPath, path);
                }
            }
            finally
            {
                if (File.Exists(temporaryPath))
                {
                    File.Delete(temporaryPath);
                }
            }
        }
    }
}
